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
/// <param name="telemetry">The horizon's measures.</param>
internal sealed class TransactionHorizonStrategy(
    NpgsqlDataSource dataSource,
    TransactionHorizonOptions options,
    TimeProvider timeProvider,
    TransactionHorizonTelemetry telemetry) : IJournalRelayStrategy
{
    /// <inheritdoc />
    public RelayOrdering Ordering => RelayOrdering.PerPartition;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">Two of the aggregate types' lock keys collide.</exception>
    public async Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken)
    {
        var catalog = await ReadCatalogAsync(cancellationToken);
        var selected = Select(catalog, options).ToList();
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
                    timeProvider,
                    telemetry);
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
    /// Checks the role, the schema version, the schemas, the catalog, the rights on and the columns of every journal
    /// table the relay reads and of <c>relays.checkpoints</c>, and the relay's indexes (see
    /// <see cref="TransactionHorizonValidator"/>).
    /// </remarks>
    public Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(
        string relay,
        CancellationToken cancellationToken) =>
        new TransactionHorizonValidator(dataSource, options).ValidateAsync(relay, cancellationToken);

    /// <summary>
    /// Reads the catalog: every aggregate type, its table, and whether the table has the relay's column.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The catalogued table of each aggregate type.</returns>
    internal static async Task<Dictionary<string, CataloguedTable>> ReadCatalogAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        Dictionary<string, CataloguedTable> catalog = new(StringComparer.Ordinal);
        await using var command = new NpgsqlCommand(TransactionHorizonStatements.Catalog, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            catalog[reader.GetString(0)] = new CataloguedTable(reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3));
        }

        return catalog;
    }

    /// <summary>
    /// Returns the catalogued aggregate types a relay reads: the listed ones, or every one, with the table derived
    /// from it, in ordinal order. One whose table exists without the relay's column isn't read, even listed, which the
    /// startup checks report.
    /// </summary>
    /// <param name="catalog">The catalog.</param>
    /// <param name="options">The relay's options.</param>
    /// <returns>The aggregate types.</returns>
    internal static IEnumerable<string> Select(Dictionary<string, CataloguedTable> catalog, TransactionHorizonOptions options) =>
        catalog
            .Where(entry => options.AggregateTypes.Count == 0 || options.AggregateTypes.Contains(entry.Key, StringComparer.Ordinal))
            .Where(entry => string.Equals(Derive(entry.Key), entry.Value.TableName, StringComparison.Ordinal))
            .Where(entry => !entry.Value.IsNotOptedIn)
            .Select(entry => entry.Key)
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// Returns the table name derived from an aggregate type.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>The table name, or <see langword="null"/> when the name it gives breaks the rules.</returns>
    internal static string? Derive(string aggregateType)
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

    /// <summary>
    /// Describes the aggregate types whose lock keys collide for a relay.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="collisions">The groups of aggregate types whose keys collide.</param>
    /// <returns>The message.</returns>
    internal static string DescribeCollisions(string relay, IReadOnlyList<IReadOnlyList<string>> collisions) =>
        $"The relay '{relay}' can't claim these aggregate types apart, since their lock keys collide: "
        + string.Join("; ", collisions.Select(group => string.Join(", ", group.Select(type => $"'{type}'"))))
        + ". Relay them with another relay name, or list fewer in "
        + $"{nameof(TransactionHorizonOptions.AggregateTypes)}.";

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

    private async Task<Dictionary<string, CataloguedTable>> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await ReadCatalogAsync(connection, cancellationToken);
    }
}
