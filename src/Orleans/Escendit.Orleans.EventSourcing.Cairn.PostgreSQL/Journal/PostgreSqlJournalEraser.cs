// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Npgsql;

/// <summary>
/// Erases organizations from the journal on PostgreSQL: from every journal table in the catalog
/// <c>journals.aggregates</c>, and from its snapshot table, in one transaction.
/// </summary>
/// <param name="dataSource">
/// The data source, for a role with <c>SELECT</c> and <c>DELETE</c> on the journal tables and the snapshot tables.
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
        if (tables.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        // Each table's events, then its snapshots, which are derived from them and erased with them.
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
