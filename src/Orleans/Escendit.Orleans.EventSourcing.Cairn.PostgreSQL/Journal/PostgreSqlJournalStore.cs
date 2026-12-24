// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;

using System.Data;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// The journal store and snapshot store on PostgreSQL. It only reads and inserts events: the silo's role needs
/// <c>SELECT</c> and <c>INSERT</c> on the journal tables, and nothing more. It reads, inserts, and replaces snapshots,
/// so the role needs <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on the snapshot tables, and never <c>DELETE</c>.
/// </summary>
/// <param name="dataSource">The data source.</param>
internal sealed class PostgreSqlJournalStore(NpgsqlDataSource dataSource) : IJournalStore, IJournalSnapshotStore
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

        // Only the guarded inserts, and nothing before them: the transaction takes its id at its first write, after
        // its guard has seen the previous version committed, so the relay's transaction horizon reads each stream in
        // version order (ADR 0007). Anything written earlier in this transaction, such as an outbox row, breaks that.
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
        var statements = _statements.Get(stream.AggregateType);
        return ReadCoreAsync(statements.Read, stream, null, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// One statement: the snapshot by its primary key, and the journal row at its version by the journal table's.
    /// The data is sent only for a snapshot that may be read.
    /// </remarks>
    public async Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckStream(stream);
        ArgumentNullException.ThrowIfNull(stateHash);
        var statements = _statements.Get(stream.AggregateType);

        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection);
        var read = new NpgsqlBatchCommand(statements.ReadSnapshot);
        read.Parameters.Add(Text(stream.Organization));
        read.Parameters.Add(Text(stream.AggregateId));
        read.Parameters.Add(Integer(stateVersion));
        read.Parameters.Add(Text(stateHash));
        batch.BatchCommands.Add(read);

        await using var reader = await batch.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new JournalSnapshotRead(JournalSnapshotStatus.Missing, null);
        }

        // In the order of the statement's columns: the reader is sequential.
        var version = await reader.GetFieldValueAsync<int>(0, cancellationToken);
        var stateMatches = await reader.GetFieldValueAsync<bool>(1, cancellationToken);
        var eventMatches = await reader.GetFieldValueAsync<bool>(2, cancellationToken);
        var data = await GetDataAsync(reader, 3, cancellationToken);
        if (!stateMatches)
        {
            return new JournalSnapshotRead(JournalSnapshotStatus.StateMismatch, null);
        }

        return eventMatches && data is { } bytes
            ? new JournalSnapshotRead(
                JournalSnapshotStatus.Usable,
                new JournalSnapshot(version, stateVersion, stateHash, bytes))
            : new JournalSnapshotRead(JournalSnapshotStatus.EventMismatch, null);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken)
    {
        // Checked here, not when the enumeration starts.
        JournalEventGuard.CheckStream(stream);
        ArgumentOutOfRangeException.ThrowIfNegative(version);
        var statements = _statements.Get(stream.AggregateType);
        return ReadCoreAsync(statements.ReadAfter, stream, version, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// One upsert, never in an append's transaction. It copies the event's id from the journal row at the snapshot's
    /// version, so it writes nothing when that event isn't stored.
    /// </remarks>
    public async Task<bool> WriteSnapshotAsync(
        JournalStreamId stream,
        JournalSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        JournalEventGuard.CheckSnapshot(stream, snapshot);
        var statements = _statements.Get(stream.AggregateType);

        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection);
        var upsert = new NpgsqlBatchCommand(statements.UpsertSnapshot);
        upsert.Parameters.Add(Text(stream.Organization));
        upsert.Parameters.Add(Text(stream.AggregateId));
        upsert.Parameters.Add(Integer(snapshot.Version));
        upsert.Parameters.Add(Integer(snapshot.StateVersion));
        upsert.Parameters.Add(Text(snapshot.StateHash));
        upsert.Parameters.Add(Json(snapshot.Data));
        batch.BatchCommands.Add(upsert);
        return await batch.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static NpgsqlBatchCommand CreateInsert(string sql, JournalStreamId stream, int version, JournalEvent @event)
    {
        // In the order of JournalColumns.Written.
        var insert = new NpgsqlBatchCommand(sql);
        var parameters = insert.Parameters;
        parameters.Add(Text(stream.Organization));
        parameters.Add(Text(stream.AggregateId));
        parameters.Add(Integer(version));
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
    private static NpgsqlParameter<int> Integer(int value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Integer, TypedValue = value };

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

    // Reads a stream's events with the read statement, or the read after a version with that version.
    private async IAsyncEnumerable<RecordedJournalEvent> ReadCoreAsync(
        string sql,
        JournalStreamId stream,
        int? afterVersion,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using var connection = await DataSource.OpenConnectionAsync(cancellationToken);
        await using var batch = new NpgsqlBatch(connection);
        var read = new NpgsqlBatchCommand(sql);
        read.Parameters.Add(Text(stream.Organization));
        read.Parameters.Add(Text(stream.AggregateId));
        if (afterVersion is { } version)
        {
            read.Parameters.Add(Integer(version));
        }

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
