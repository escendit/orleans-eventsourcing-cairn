// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using System.Data;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// The journal store on PostgreSQL. It only reads and inserts: the silo's role needs <c>SELECT</c> and <c>INSERT</c>
/// on the journal tables, and nothing more.
/// </summary>
/// <param name="dataSource">The data source.</param>
internal sealed class PostgreSqlJournalStore(NpgsqlDataSource dataSource) : IJournalStore
{
    private readonly JournalStatementCache _statements = new();

    /// <summary>
    /// Gets the data source the store uses.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource DataSource { get; } = dataSource;

    /// <inheritdoc />
    /// <remarks>
    /// The events are inserted in one transaction. Each one goes in only as the stream's first event or right after
    /// the previous version, so the append is a conflict, and rolls back, when the stream isn't at
    /// <paramref name="expectedVersion"/>: either another writer took one of the versions (a primary key violation),
    /// or the stream hasn't reached that version (an insert that adds no row). Every other error throws, including a
    /// duplicate event id.
    /// </remarks>
    public async Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckAppend(stream, expectedVersion, events);
        var statements = _statements.Get(stream.AggregateType);

        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection, transaction);
        for (var i = 0; i < events.Count; i++)
        {
            batch.BatchCommands.Add(CreateInsert(statements.Insert, stream, expectedVersion + i + 1, events[i]));
        }

        try
        {
            await batch.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (
            exception.SqlState == PostgresErrorCodes.UniqueViolation
            && string.Equals(exception.ConstraintName, statements.PrimaryKey, StringComparison.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        foreach (var insert in batch.BatchCommands)
        {
            if (insert.RecordsAffected == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAsync(
        JournalStreamId stream,
        CancellationToken cancellationToken)
    {
        // Checked here, not when the enumeration starts.
        JournalEventGuard.CheckStream(stream);
        return ReadCoreAsync(_statements.Get(stream.AggregateType), stream, cancellationToken);
    }

    private static NpgsqlBatchCommand CreateInsert(string sql, JournalStreamId stream, int version, JournalEvent @event)
    {
        // In the order of JournalColumns.Written.
        var insert = new NpgsqlBatchCommand(sql);
        var parameters = insert.Parameters;
        parameters.Add(Text(stream.Organization));
        parameters.Add(Text(stream.AggregateId));
        parameters.Add(new NpgsqlParameter<int> { NpgsqlDbType = NpgsqlDbType.Integer, TypedValue = version });
        parameters.Add(Uuid(@event.Id));
        parameters.Add(Text(@event.Source));
        parameters.Add(Text(@event.Type));
        parameters.Add(Text(@event.DataContentType));
        parameters.Add(Text(@event.DataSchema));
        parameters.Add(Text(@event.PartitionKey));
        parameters.Add(Json(@event.Data));
        parameters.Add(Text(@event.DataRef));
        parameters.Add(Uuid(@event.CorrelationId));
        parameters.Add(Uuid(@event.CausationId));
        parameters.Add(Text(@event.TraceParent));
        parameters.Add(Text(@event.TraceState));
        parameters.Add(Text(@event.AuthType));
        parameters.Add(Text(@event.AuthId));
        parameters.Add(Time(@event.OccurredAt));
        parameters.Add(Time(@event.RaisedAt));
        return insert;
    }

    // Every parameter has its type set, so a null is typed too.
    private static NpgsqlParameter Text(string? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, Value = value ?? (object)DBNull.Value };

    private static NpgsqlParameter Uuid(Guid? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = value ?? (object)DBNull.Value };

    // The bytes go to the json column as they are: json, unlike jsonb, keeps its input text exactly.
    private static NpgsqlParameter Json(ReadOnlyMemory<byte>? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Json, Value = value?.ToArray() ?? (object)DBNull.Value };

    private static NpgsqlParameter<DateTimeOffset> Time(DateTimeOffset value) =>
        new() { NpgsqlDbType = NpgsqlDbType.TimestampTz, TypedValue = value };

    private static async Task<string?> GetTextAsync(NpgsqlDataReader reader, int ordinal, CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : await reader.GetFieldValueAsync<string>(ordinal, cancellationToken);

    // Not a conditional on byte[]: a null array converts to an empty ReadOnlyMemory<byte>, not to null.
    private static async Task<ReadOnlyMemory<byte>?> GetDataAsync(
        NpgsqlDataReader reader,
        int ordinal,
        CancellationToken cancellationToken)
    {
        if (await reader.IsDBNullAsync(ordinal, cancellationToken))
        {
            return null;
        }

        return await reader.GetFieldValueAsync<byte[]>(ordinal, cancellationToken);
    }

    private static async Task<RecordedJournalEvent> ReadEventAsync(
        NpgsqlDataReader reader,
        CancellationToken cancellationToken)
    {
        // In the order of JournalColumns.Read: the reader is sequential, so each column is read once, in order.
        var version = await reader.GetFieldValueAsync<int>(0, cancellationToken);
        var @event = new JournalEvent
        {
            Id = await reader.GetFieldValueAsync<Guid>(1, cancellationToken),
            Source = await reader.GetFieldValueAsync<string>(2, cancellationToken),
            Type = await reader.GetFieldValueAsync<string>(3, cancellationToken),
            DataContentType = await reader.GetFieldValueAsync<string>(4, cancellationToken),
            DataSchema = await GetTextAsync(reader, 5, cancellationToken),
            PartitionKey = await GetTextAsync(reader, 6, cancellationToken),
            Data = await GetDataAsync(reader, 7, cancellationToken),
            DataRef = await GetTextAsync(reader, 8, cancellationToken),
            CorrelationId = await reader.GetFieldValueAsync<Guid?>(9, cancellationToken),
            CausationId = await reader.GetFieldValueAsync<Guid?>(10, cancellationToken),
            TraceParent = await GetTextAsync(reader, 11, cancellationToken),
            TraceState = await GetTextAsync(reader, 12, cancellationToken),
            AuthType = await reader.GetFieldValueAsync<string>(13, cancellationToken),
            AuthId = await reader.GetFieldValueAsync<string>(14, cancellationToken),
            OccurredAt = await reader.GetFieldValueAsync<DateTimeOffset>(15, cancellationToken),
            RaisedAt = await reader.GetFieldValueAsync<DateTimeOffset>(16, cancellationToken),
        };
        var recordedAt = await reader.GetFieldValueAsync<DateTimeOffset>(17, cancellationToken);
        return new RecordedJournalEvent(version, @event, recordedAt);
    }

    private async IAsyncEnumerable<RecordedJournalEvent> ReadCoreAsync(
        JournalTableStatements statements,
        JournalStreamId stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection);
        var read = new NpgsqlBatchCommand(statements.Read);
        read.Parameters.Add(Text(stream.Organization));
        read.Parameters.Add(Text(stream.AggregateId));
        batch.BatchCommands.Add(read);

        // Sequential: rows are streamed from the server, never buffered whole.
        await using var reader = await batch.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            // ReadAsync doesn't check the token for a row that's already buffered.
            cancellationToken.ThrowIfCancellationRequested();
            yield return await ReadEventAsync(reader, cancellationToken);
        }
    }
}
