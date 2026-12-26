// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Npgsql;

/// <summary>
/// Erases organizations from the journal on PostgreSQL: from every journal table in the catalog
/// <c>journals.aggregates</c>, or from the listed aggregate types' tables only, and from their snapshot tables, in one
/// transaction.
/// </summary>
/// <param name="dataSource">
/// The data source, for a role with <c>SELECT</c> on <c>journals.aggregates</c>, and <c>SELECT</c> and <c>DELETE</c>
/// on the journal tables and the snapshot tables it erases from.
/// </param>
internal sealed class PostgreSqlJournalEraser(NpgsqlDataSource dataSource) : IJournalEraser
{
    // Constant: the catalog's rows are read as values, never spliced into SQL.
    private const string CatalogQuery =
        $"""
        SELECT {JournalSchema.AggregateTypeColumn}, {JournalSchema.TableNameColumn}
        FROM {JournalSchema.Name}.{JournalSchema.Catalog}
        ORDER BY {JournalSchema.TableNameColumn}
        """;

    // Constant too: the listed aggregate types are a parameter, $1, a text[].
    private const string ListedCatalogQuery =
        $"""
        SELECT {JournalSchema.AggregateTypeColumn}, {JournalSchema.TableNameColumn}
        FROM {JournalSchema.Name}.{JournalSchema.Catalog}
        WHERE {JournalSchema.AggregateTypeColumn} = ANY($1)
        ORDER BY {JournalSchema.TableNameColumn}
        """;

    private readonly JournalStatementCache _statements = new();

    /// <summary>
    /// Gets the data source the eraser uses.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource DataSource { get; } = dataSource;

    /// <inheritdoc />
    /// <remarks>
    /// Each catalog row's table must be the one its aggregate type derives, the way <c>Create.JournalTable</c> names
    /// it: the table to delete from is derived again from the aggregate type, never taken from the catalog. A row
    /// that doesn't match throws an <see cref="InvalidOperationException"/>, and nothing is deleted.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A catalog row doesn't name its aggregate type's table.</exception>
    public async Task<long> EraseOrganizationAsync(string organization, CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckOrganization(organization);

        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var tables = await ReadCatalogAsync(connection, transaction, cancellationToken);
        return await EraseAsync(connection, transaction, tables, organization, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Only the listed aggregate types' catalog rows are read. Each must exist, and name the table its aggregate type
    /// derives, the way <c>Create.JournalTable</c> names it; the table to delete from is derived from the aggregate
    /// type, never taken from the catalog. A listed aggregate type without a row, or with a row that doesn't match,
    /// throws an <see cref="InvalidOperationException"/>, and nothing is deleted.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// A listed aggregate type isn't in the catalog, or its catalog row doesn't name its table.
    /// </exception>
    public async Task<long> EraseOrganizationAsync(
        string organization,
        IReadOnlyCollection<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckOrganization(organization);
        var listed = CheckAggregateTypes(aggregateTypes);

        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var tables = await ReadListedCatalogAsync(connection, transaction, listed, cancellationToken);
        return await EraseAsync(connection, transaction, tables, organization, cancellationToken);
    }

    // Each table's events, then its snapshots, which are derived from them and erased with them, in one batch, then
    // the commit.
    private static async Task<long> EraseAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        List<JournalTableStatements> tables,
        string organization,
        CancellationToken cancellationToken)
    {
        if (tables.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        await using var batch = new NpgsqlBatch(connection, transaction);
        List<NpgsqlBatchCommand> eventDeletes = [];
        foreach (var statements in tables)
        {
            var delete = Delete(statements.DeleteOrganization, organization);
            eventDeletes.Add(delete);
            batch.BatchCommands.Add(delete);
            batch.BatchCommands.Add(Delete(statements.DeleteSnapshotsOfOrganization, organization));
        }

        await batch.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The number of events, not of snapshots.
        return eventDeletes.Sum(delete => (long)delete.RecordsAffected);
    }

    private static NpgsqlBatchCommand Delete(string sql, string organization)
    {
        var delete = new NpgsqlBatchCommand(sql);
        delete.Parameters.Add(new NpgsqlParameter<string> { TypedValue = organization });
        return delete;
    }

    // Every aggregate type is set and gives a valid table name, so nothing invalid reaches the database. Each is kept
    // once, in the order first listed.
    private Dictionary<string, JournalTableStatements> CheckAggregateTypes(IReadOnlyCollection<string> aggregateTypes)
    {
        ArgumentNullException.ThrowIfNull(aggregateTypes);
        if (aggregateTypes.Count == 0)
        {
            throw new ArgumentException("List at least one aggregate type to erase from.", nameof(aggregateTypes));
        }

        Dictionary<string, JournalTableStatements> listed = new(StringComparer.Ordinal);
        foreach (var aggregateType in aggregateTypes)
        {
            if (string.IsNullOrWhiteSpace(aggregateType))
            {
                throw new ArgumentException(
                    "An aggregate type to erase from is null, empty, or only white space.",
                    nameof(aggregateTypes));
            }

            if (listed.ContainsKey(aggregateType))
            {
                continue;
            }

            try
            {
                listed.Add(aggregateType, _statements.Get(aggregateType));
            }
            catch (ArgumentException exception)
            {
                throw new ArgumentException(
                    $"The aggregate type '{aggregateType}' isn't valid: {exception.Message}",
                    nameof(aggregateTypes),
                    exception);
            }
        }

        return listed;
    }

    private async Task<List<JournalTableStatements>> ReadCatalogAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(CatalogQuery, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<JournalTableStatements> tables = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            var aggregateType = reader.GetString(0);
            var tableName = reader.GetString(1);
            tables.Add(GetStatements(aggregateType, tableName));
        }

        return tables;
    }

    // Reads the listed aggregate types' rows, in table name order, as the full catalog is read, so two erasures take
    // their locks in the same order.
    private async Task<List<JournalTableStatements>> ReadListedCatalogAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Dictionary<string, JournalTableStatements> listed,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(ListedCatalogQuery, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = [.. listed.Keys] });
        List<JournalTableStatements> tables = [];
        HashSet<string> found = new(StringComparer.Ordinal);
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var aggregateType = reader.GetString(0);
                var tableName = reader.GetString(1);
                tables.Add(GetStatements(aggregateType, tableName));
                found.Add(aggregateType);
            }
        }

        foreach (var aggregateType in listed.Keys)
        {
            if (!found.Contains(aggregateType))
            {
                throw new InvalidOperationException(
                    $"The aggregate type '{aggregateType}' isn't in the catalog "
                    + $"{JournalSchema.Name}.{JournalSchema.Catalog}. Nothing was deleted.");
            }
        }

        return tables;
    }

    private JournalTableStatements GetStatements(string aggregateType, string tableName)
    {
        JournalTableStatements statements;
        try
        {
            statements = _statements.Get(aggregateType);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                $"The catalog row for the aggregate type '{aggregateType}' names the table '{tableName}', but the "
                + "aggregate type doesn't give a valid journal table name. Nothing was deleted.",
                exception);
        }

        return string.Equals(statements.TableName, tableName, StringComparison.Ordinal)
            ? statements
            : throw new InvalidOperationException(
                $"The catalog row for the aggregate type '{aggregateType}' names the table '{tableName}', not "
                + $"'{statements.TableName}'. Nothing was deleted.");
    }
}
