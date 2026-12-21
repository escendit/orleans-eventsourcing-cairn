// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Conflicts;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;
using Npgsql;

/// <summary>
/// A minimal <see cref="IConflictProbeLog"/> on PostgreSQL: one row per event, and a conflict is a unique-key
/// violation on <c>(aggregate_id, version)</c>, reported as <see langword="false"/>. Every other error throws.
/// </summary>
/// <param name="dataSource">The data source.</param>
public sealed class PostgreSqlConflictProbeLog(NpgsqlDataSource dataSource) : IConflictProbeLog
{
    private const string PrimaryKey = "events_pkey";

    /// <summary>
    /// Creates the schema and the table, if they don't exist yet. Test-only DDL.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the table exists.</returns>
    public async Task CreateTableAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            CREATE SCHEMA IF NOT EXISTS write_conflict;
            CREATE TABLE IF NOT EXISTS write_conflict.events (
                aggregate_id text NOT NULL,
                version integer NOT NULL,
                event_id text NOT NULL,
                kind text NOT NULL,
                amount integer NOT NULL,
                CONSTRAINT {PrimaryKey} PRIMARY KEY (aggregate_id, version)
            );
            """);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConflictProbeEvent>> ReadAsync(string stream, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """
            SELECT event_id, kind, amount
            FROM write_conflict.events
            WHERE aggregate_id = $1
            ORDER BY version
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = stream });
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<ConflictProbeEvent>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var eventId = reader.GetString(0);
            var amount = reader.GetInt32(2);
            events.Add(reader.GetString(1) switch
            {
                "deposited" => new Deposited(amount, eventId),
                "withdrawn" => new Withdrawn(amount, eventId),
                var kind => throw new InvalidOperationException($"Unknown event kind '{kind}'."),
            });
        }

        return events;
    }

    /// <inheritdoc />
    public async Task<bool> AppendAsync(
        string stream,
        int expectedVersion,
        IReadOnlyList<ConflictProbeEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection, transaction);
        for (var i = 0; i < events.Count; i++)
        {
            var (kind, amount) = events[i] switch
            {
                Deposited deposited => ("deposited", deposited.Amount),
                Withdrawn withdrawn => ("withdrawn", withdrawn.Amount),
                var @event => throw new ArgumentException($"Unknown event type {@event.GetType()}.", nameof(events)),
            };
            var insert = new NpgsqlBatchCommand(
                """
                INSERT INTO write_conflict.events (aggregate_id, version, event_id, kind, amount)
                VALUES ($1, $2, $3, $4, $5)
                """);
            insert.Parameters.Add(new NpgsqlParameter { Value = stream });
            insert.Parameters.Add(new NpgsqlParameter { Value = expectedVersion + i + 1 });
            insert.Parameters.Add(new NpgsqlParameter { Value = events[i].EventId });
            insert.Parameters.Add(new NpgsqlParameter { Value = kind });
            insert.Parameters.Add(new NpgsqlParameter { Value = amount });
            batch.BatchCommands.Add(insert);
        }

        try
        {
            await batch.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation && exception.ConstraintName == PrimaryKey)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
