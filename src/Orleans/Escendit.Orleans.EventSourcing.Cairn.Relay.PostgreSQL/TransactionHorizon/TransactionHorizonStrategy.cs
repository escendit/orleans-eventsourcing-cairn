// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// The transaction horizon: each aggregate type's journal table is a partition, read below the oldest transaction
/// still running, in <c>(transaction_id, position)</c> order, and claimed with a session advisory lock (see ADR
/// 0007).
/// </summary>
/// <param name="dataSource">The relay's data source, never the silo's.</param>
/// <param name="options">The relay's options, validated.</param>
/// <param name="timeProvider">The clock every wait goes through.</param>
internal sealed class TransactionHorizonStrategy(
    NpgsqlDataSource dataSource,
    TransactionHorizonOptions options,
    TimeProvider timeProvider) : IJournalRelayStrategy
{
    /// <inheritdoc />
    public RelayOrdering Ordering => RelayOrdering.PerPartition;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Two of the aggregate types' lock keys collide.</exception>
    public async Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken)
    {
        var catalog = await ReadCatalogAsync(cancellationToken);
        var selected = Select(catalog).ToList();
        var collisions = RelayLockKey.FindCollisions(relay, selected);
        if (collisions.Count > 0)
        {
            throw new InvalidOperationException(DescribeCollisions(relay, collisions));
        }

        return [.. selected.Select(aggregateType => new RelayPartition(aggregateType))];
    }

    /// <inheritdoc />
    public async Task<IRelayClaim?> TryClaimAsync(
        string relay,
        RelayPartition partition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(partition);
        var statements = TransactionHorizonStatements.For(partition.Name);
        var key = RelayLockKey.For(relay, partition.Name);
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var locked = false;
        try
        {
            await using (var tryLock = new NpgsqlCommand(TransactionHorizonStatements.TryLock, connection))
            {
                tryLock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = RelayLockKey.ClassId });
                tryLock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = key });
                locked = await tryLock.ExecuteScalarAsync(cancellationToken) is true;
            }

            if (locked)
            {
                var checkpoint = await ReadCheckpointAsync(connection, relay, partition.Name, cancellationToken);
                return new TransactionHorizonClaim(
                    connection,
                    relay,
                    partition.Name,
                    key,
                    statements,
                    checkpoint,
                    options,
                    timeProvider);
            }
        }
        catch
        {
            if (locked)
            {
                await UnlockAsync(connection, key);
            }

            await connection.DisposeAsync();
            throw;
        }

        // Another instance holds the partition.
        await connection.DisposeAsync();
        return null;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Checks the schema version, that every aggregate type in <see cref="TransactionHorizonOptions.AggregateTypes"/>
    /// is catalogued with the table derived from it, and that no two aggregate types' lock keys collide.
    /// </remarks>
    public async Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(
        string relay,
        CancellationToken cancellationToken)
    {
        List<RelayValidationFinding> findings = [];
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (await CheckSchemaVersionAsync(connection, cancellationToken) is { } versionFinding)
        {
            findings.Add(versionFinding);
            return findings;
        }

        var catalog = await ReadCatalogAsync(connection, cancellationToken);
        foreach (var (aggregateType, tableName) in catalog)
        {
            if (!string.Equals(Derive(aggregateType), tableName, StringComparison.Ordinal))
            {
                var message =
                    $"The aggregate type '{aggregateType}' is catalogued with the table '{tableName}', which isn't "
                    + "the name derived from it, so the relay doesn't read it.";
                findings.Add(new RelayValidationFinding(aggregateType, RelayFindingSeverity.Error, message));
            }
        }

        foreach (var aggregateType in options.AggregateTypes.Where(type => !catalog.ContainsKey(type)))
        {
            var message =
                $"The aggregate type '{aggregateType}' is listed in {nameof(TransactionHorizonOptions.AggregateTypes)}, "
                + $"but isn't in {JournalSchema.Name}.{JournalSchema.Catalog}.";
            findings.Add(new RelayValidationFinding(aggregateType, RelayFindingSeverity.Error, message));
        }

        var collisions = RelayLockKey.FindCollisions(relay, Select(catalog));
        if (collisions.Count > 0)
        {
            findings.Add(new RelayValidationFinding(null, RelayFindingSeverity.Error, DescribeCollisions(relay, collisions)));
        }

        return findings;
    }

    // Releases a lock taken for a claim that failed, before its connection goes back to the pool, which keeps the lock
    // until it resets the connection, if ever. A connection that's gone took the lock with it.
    private static async Task UnlockAsync(NpgsqlConnection connection, int key)
    {
        if (connection.State != System.Data.ConnectionState.Open)
        {
            return;
        }

        try
        {
            await using var unlock = new NpgsqlCommand(TransactionHorizonStatements.Unlock, connection);
            unlock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = RelayLockKey.ClassId });
            unlock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = key });
            await unlock.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (NpgsqlException)
        {
            // The connection broke meanwhile, and the lock went with it.
        }
    }

    private static string? Derive(string aggregateType)
    {
        try
        {
            return JournalTableName.FromAggregateType(aggregateType);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string DescribeCollisions(string relay, IReadOnlyList<IReadOnlyList<string>> collisions) =>
        $"The relay '{relay}' can't claim these aggregate types apart, since their lock keys collide: "
        + string.Join("; ", collisions.Select(group => string.Join(", ", group.Select(type => $"'{type}'"))))
        + ". Relay them with another relay name, or list fewer in "
        + $"{nameof(TransactionHorizonOptions.AggregateTypes)}.";

    private static async Task<RelayValidationFinding?> CheckSchemaVersionAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string View = $"{JournalSchema.Name}.{JournalSchema.SchemaVersionView}";
        try
        {
            await using var command = new NpgsqlCommand(TransactionHorizonStatements.SchemaVersion, connection);
            var version = await command.ExecuteScalarAsync(cancellationToken) as long?;
            if (version >= RelaySchema.RequiredVersion)
            {
                return null;
            }

            var found = version?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none";
            var message =
                $"Cairn's schema is at version {found}, older than {RelaySchema.RequiredVersion}, which the relay "
                + "needs: run Cairn's migrations.";
            return new RelayValidationFinding(null, RelayFindingSeverity.Error, message);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            const string Message =
                $"Cairn's schema has no {View}, so it's older than the version the relay needs: run Cairn's migrations.";
            return new RelayValidationFinding(null, RelayFindingSeverity.Error, Message);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            const string Message =
                $"The relay's role has no SELECT on {View}, so the schema version can't be checked: grant it with "
                + "Create.RelayAccess.";
            return new RelayValidationFinding(null, RelayFindingSeverity.Error, Message);
        }
    }

    private static async Task<Dictionary<string, string>> ReadCatalogAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        Dictionary<string, string> catalog = new(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.Catalog, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            catalog[reader.GetString(0)] = reader.GetString(1);
        }

        return catalog;
    }

    private static async Task<TransactionHorizonPosition> ReadCheckpointAsync(
        NpgsqlConnection connection,
        string relay,
        string aggregateType,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.ReadCheckpoint, connection);
        command.Parameters.Add(new NpgsqlParameter<string> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = relay });
        command.Parameters.Add(new NpgsqlParameter<string> { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = aggregateType });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new TransactionHorizonPosition(
                await reader.GetFieldValueAsync<ulong>(0, cancellationToken),
                await reader.GetFieldValueAsync<long>(1, cancellationToken))
            : TransactionHorizonPosition.Start;
    }

    private async Task<Dictionary<string, string>> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await ReadCatalogAsync(connection, cancellationToken);
    }

    // The catalogued aggregate types the relay reads: the listed ones, or every one, with the table derived from it.
    private IEnumerable<string> Select(Dictionary<string, string> catalog) =>
        catalog
            .Where(entry => options.AggregateTypes.Count == 0 || options.AggregateTypes.Contains(entry.Key, StringComparer.Ordinal))
            .Where(entry => string.Equals(Derive(entry.Key), entry.Value, StringComparison.Ordinal))
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal);
}
