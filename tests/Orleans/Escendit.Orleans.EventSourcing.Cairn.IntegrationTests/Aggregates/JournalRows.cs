// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// Writes and reads rows of <c>journals.sales_order</c> in SQL, as the database's owner, past the journal store: to
/// seed rows that older code wrote, and to read them back exactly as stored.
/// </summary>
public static class JournalRows
{
    // Every column a fixture records. position comes from the sequence.
    private const string Insert =
        """
        INSERT INTO journals.sales_order
            (organization, aggregate_id, version, id, source, type, datacontenttype, dataschema, partitionkey, data,
             dataref, correlationid, causationid, traceparent, tracestate, authtype, authid, occurred_at, raised_at,
             recorded_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20)
        """;

    private const string Select =
        """
        SELECT version, stored::text, data::text
        FROM journals.sales_order AS stored
        WHERE organization = $1 AND aggregate_id = $2
        ORDER BY version
        """;

    /// <summary>
    /// Inserts fixtures as rows, every column as the fixture records it, <c>recorded_at</c> included.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="fixtures">The fixtures, of <c>sales.order</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the rows are inserted.</returns>
    public static async Task SeedAsync(
        JournalDatabase database,
        IEnumerable<EventFixture> fixtures,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(fixtures);
        foreach (var fixture in fixtures)
        {
            var @event = fixture.Recorded.Event;
            await using var command = database.DataSource.CreateCommand(Insert);
            command.Parameters.Add(Text(fixture.Stream.Organization));
            command.Parameters.Add(Text(fixture.Stream.AggregateId));
            command.Parameters.Add(new NpgsqlParameter { Value = fixture.Recorded.Version });
            command.Parameters.Add(new NpgsqlParameter { Value = @event.Id });
            command.Parameters.Add(Text(@event.Source));
            command.Parameters.Add(Text(@event.Type));
            command.Parameters.Add(Text(@event.DataContentType));
            command.Parameters.Add(Text(@event.DataSchema));
            command.Parameters.Add(Text(@event.PartitionKey));
            command.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Json,
                Value = @event.Data is { } data ? Encoding.UTF8.GetString(data.Span) : DBNull.Value,
            });
            command.Parameters.Add(Text(@event.DataRef));
            command.Parameters.Add(Uuid(@event.CorrelationId));
            command.Parameters.Add(Uuid(@event.CausationId));
            command.Parameters.Add(Text(@event.TraceParent));
            command.Parameters.Add(Text(@event.TraceState));
            command.Parameters.Add(Text(@event.AuthType));
            command.Parameters.Add(Text(@event.AuthId));
            command.Parameters.Add(new NpgsqlParameter { Value = @event.OccurredAt });
            command.Parameters.Add(new NpgsqlParameter { Value = @event.RaisedAt });
            command.Parameters.Add(new NpgsqlParameter { Value = fixture.Recorded.RecordedAt });
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    /// <summary>
    /// Reads a stream's rows as PostgreSQL renders them, in version order.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="organization">The organization.</param>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The rows.</returns>
    public static async Task<IReadOnlyList<RawJournalRow>> ReadAsync(
        JournalDatabase database,
        string organization,
        string aggregateId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        await using var command = database.DataSource.CreateCommand(Select);
        command.Parameters.Add(Text(organization));
        command.Parameters.Add(Text(aggregateId));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<RawJournalRow> rows = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new RawJournalRow(
                reader.GetInt32(0),
                reader.GetString(1),
                await reader.IsDBNullAsync(2, cancellationToken) ? null : reader.GetString(2)));
        }

        return rows;
    }

    private static NpgsqlParameter Text(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Uuid(Guid? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value.HasValue ? value.Value : DBNull.Value };
}
