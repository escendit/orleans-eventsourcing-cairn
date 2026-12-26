// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Npgsql;
using NpgsqlTypes;

/// <summary>
/// One relay instance's claim on an aggregate type: a session advisory lock held on a connection of its own, which
/// also reads the events and saves the checkpoint, one short statement at a time, so it never holds a transaction id
/// while it waits (see ADR 0007). It measures what holds the horizon back on the same connection, after a read and while
/// the relay holds a batch it read, at most once per <see cref="TransactionHorizonOptions.PollMaxDelay"/>.
/// </summary>
internal sealed class TransactionHorizonClaim : IRelayClaim
{
    private readonly NpgsqlConnection _connection;
    private readonly string _relay;
    private readonly string _aggregateType;
    private readonly int _key;
    private readonly TransactionHorizonStatements _statements;
    private readonly TransactionHorizonOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly TransactionHorizonTelemetry _telemetry;
    private readonly CancellationTokenSource _lost = new();
    private readonly CancellationTokenSource _disposing = new();

    // One statement at a time on the connection: the reads, the checkpoints, and the lock checks.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Task _lockCheck;
    private Task _measuringWhileHeld = Task.CompletedTask;
    private TransactionHorizonPosition _read;
    private long? _measuredAt;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TransactionHorizonClaim"/> class, and starts checking its lock.
    /// </summary>
    /// <param name="connection">The connection that holds the lock, which the claim now owns.</param>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="key">The lock's key, the second half after <see cref="RelayLockKey.ClassId"/>.</param>
    /// <param name="statements">The aggregate type's statements.</param>
    /// <param name="checkpoint">The last acknowledged position, or <see cref="TransactionHorizonPosition.Start"/>.</param>
    /// <param name="options">The relay's options.</param>
    /// <param name="timeProvider">The clock every wait goes through.</param>
    /// <param name="telemetry">The horizon's measures, which the claim sets for its partition.</param>
    [SuppressMessage(
        "Major Code Smell",
        "S107:Methods should not have too many parameters",
        Justification = "Deliberate: the strategy's only call site hands over everything the claim owns at once; grouping them would add a type with no other use.")]
    public TransactionHorizonClaim(
        NpgsqlConnection connection,
        string relay,
        string aggregateType,
        int key,
        TransactionHorizonStatements statements,
        TransactionHorizonPosition checkpoint,
        TransactionHorizonOptions options,
        TimeProvider timeProvider,
        TransactionHorizonTelemetry telemetry)
    {
        _connection = connection;
        _relay = relay;
        _aggregateType = aggregateType;
        _key = key;
        _statements = statements;
        _read = checkpoint;
        _options = options;
        _timeProvider = timeProvider;
        _telemetry = telemetry;
        _lockCheck = CheckLockAsync(_disposing.Token);
    }

    /// <inheritdoc />
    public CancellationToken Lost => _lost.Token;

    /// <inheritdoc />
    public async IAsyncEnumerable<RelayBatch> ReadAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var delay = _options.PollMinDelay;
        while (!cancellationToken.IsCancellationRequested)
        {
            // One row more than a batch says whether more follows it (ADR 0010); it isn't yielded, so it's read again.
            var events = await UseConnectionAsync(ReadBatchAsync, cancellationToken);
            await MeasureAsync(cancellationToken);
            var hasMore = events.Count > _options.BatchSize;
            if (hasMore)
            {
                events.RemoveAt(events.Count - 1);
            }

            if (events.Count == 0)
            {
                await Task.Delay(delay, _timeProvider, cancellationToken);
                delay = delay * 2 > _options.PollMaxDelay ? _options.PollMaxDelay : delay * 2;
                continue;
            }

            delay = _options.PollMinDelay;
            var position = events[^1].Position;
            _read = position;

            // The relay holds the batch until it's published, however long its retries take: measure meanwhile (#77).
            using var held = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposing.Token, _lost.Token);
            _measuringWhileHeld = MeasureWhileHeldAsync(held.Token, cancellationToken);
            try
            {
                yield return new RelayBatch([.. events.Select(read => read.Event)], position) { HasMore = hasMore };
            }
            finally
            {
                // Asked for the next batch, or disposed: a measure under way ends before the next read.
                await held.CancelAsync();
                await _measuringWhileHeld;
            }
        }

        // Cancelled between two reads: end as a wait that's cancelled does.
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <inheritdoc />
    public Task AcknowledgeAsync(RelayBatch batch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Position is not TransactionHorizonPosition position)
        {
            throw new ArgumentException("The batch wasn't read by the transaction horizon.", nameof(batch));
        }

        return UseConnectionAsync(
            async token =>
            {
                await using var command = new NpgsqlCommand(TransactionHorizonStatements.SaveCheckpoint, _connection);
                command.Parameters.Add(Text(_relay));
                command.Parameters.Add(Text(_aggregateType));
                command.Parameters.Add(TransactionId(position.TransactionId));
                command.Parameters.Add(new NpgsqlParameter<long> { NpgsqlDbType = NpgsqlDbType.Bigint, TypedValue = position.Position });
                await command.ExecuteNonQueryAsync(token);
                return true;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _disposing.CancelAsync();
        await _lockCheck;
        await _measuringWhileHeld;
        try
        {
            // Whenever the connection is open, lost or not: a claim lost to a failed check may still hold its lock,
            // and a pooled connection keeps it until the pool resets it, if ever. Unlocking a lock it doesn't hold
            // only returns false.
            if (_connection.State == System.Data.ConnectionState.Open)
            {
                await using var unlock = new NpgsqlCommand(TransactionHorizonStatements.Unlock, _connection);
                unlock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = RelayLockKey.ClassId });
                unlock.Parameters.Add(new NpgsqlParameter<int> { TypedValue = _key });
                await unlock.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        catch (NpgsqlException)
        {
            // The connection is gone, and the lock with it.
        }

        _telemetry.Released(_relay, _aggregateType);
        await _connection.DisposeAsync();
        _gate.Dispose();
        _lost.Dispose();
        _disposing.Dispose();
    }

    private static NpgsqlParameter<string> Text(string value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Text, TypedValue = value };

    private static NpgsqlParameter<ulong> TransactionId(ulong value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Xid8, TypedValue = value };

    private static async Task<string?> GetTextAsync(
        NpgsqlDataReader reader,
        int ordinal,
        CancellationToken cancellationToken) =>
        await reader.IsDBNullAsync(ordinal, cancellationToken)
            ? null
            : await reader.GetFieldValueAsync<string>(ordinal, cancellationToken);

    // The json column's bytes as stored: json, unlike jsonb, keeps its input text exactly.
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

    // Measures what holds the horizon back, after a read and while the relay holds a batch, at most once per longest
    // poll, whether or not the claim has caught up with it: the held event's age, and the oldest transaction's the role
    // can see. Neither depends on what the claim has read, so neither a backlog (#73) nor a publish retried (#77) leaves
    // them stale. Only one of the two calls it at a time: the read loop waits for the other before it reads again. A
    // statement that fails without breaking the connection only leaves the measures as they were.
    private async Task MeasureAsync(CancellationToken cancellationToken)
    {
        if (_measuredAt is { } measuredAt && _timeProvider.GetElapsedTime(measuredAt) < _options.PollMaxDelay)
        {
            return;
        }

        _measuredAt = _timeProvider.GetTimestamp();
        try
        {
            var (heldEventAge, transactionAge) = await UseConnectionAsync(
                async token =>
                {
                    // One round trip, the two statements apart, so each reads its own snapshot and takes no id.
                    await using var batch = new NpgsqlBatch(_connection);
                    batch.BatchCommands.Add(new NpgsqlBatchCommand(_statements.HeldEventAge));
                    batch.BatchCommands.Add(new NpgsqlBatchCommand(TransactionHorizonStatements.TransactionAge));
                    await using var reader = await batch.ExecuteReaderAsync(token);
                    await reader.ReadAsync(token);
                    var heldAge = await reader.IsDBNullAsync(0, token) ? 0 : reader.GetDouble(0);
                    await reader.NextResultAsync(token);
                    await reader.ReadAsync(token);
                    double? oldest = await reader.IsDBNullAsync(0, token) ? null : reader.GetDouble(0);
                    return (heldAge, oldest);
                },
                cancellationToken);
            _telemetry.Measured(_relay, _aggregateType, Math.Max(0, heldEventAge), transactionAge is { } age ? Math.Max(0, age) : null);
        }
        catch (PostgresException) when (_connection.State == System.Data.ConnectionState.Open)
        {
            // Such as no right on a view: the measures stay as they were, and the relay goes on.
        }
    }

    // Measures once per longest poll while the relay holds a batch, until it asks for the next one, or the claim ends
    // or is lost. The wait ends when the batch is no longer held; a statement under way doesn't, so it never leaves the
    // connection cancelled mid-statement. A connection that breaks loses the claim, as a read would: the relay sees
    // Lost cancelled. Whatever loses the claim does so before it lets the connection go, so a measure that waited for
    // the connection meanwhile finds the claim lost, and ends, rather than fail on a connection that's closed.
    private async Task MeasureWhileHeldAsync(CancellationToken held, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_options.PollMaxDelay, _timeProvider, held);
                await MeasureAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (held.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        {
            // No longer held, or the relay stops, or the claim ends or is lost.
        }
        catch (NpgsqlException)
        {
            // Lost with the connection.
        }
        catch (InvalidOperationException) when (_lost.IsCancellationRequested)
        {
            // Lost before the measure had the connection, which is closed.
        }
    }

    // Runs one statement on the connection, alone. A failure that leaves the connection broken loses the claim.
    private async Task<T> UseConnectionAsync<T>(Func<CancellationToken, Task<T>> use, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await use(cancellationToken);
        }
        catch (NpgsqlException) when (_connection.FullState.HasFlag(System.Data.ConnectionState.Broken)
            || _connection.State != System.Data.ConnectionState.Open)
        {
            await _lost.CancelAsync();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    // In the columns' order: the reader is sequential, so each column is read once, in order.
    private async Task<List<(RelayedEvent Event, TransactionHorizonPosition Position)>> ReadBatchAsync(
        CancellationToken cancellationToken)
    {
        // A batch command, as the journal store sends its statements: the table name is derived and validated.
        await using var batch = new NpgsqlBatch(_connection);
        var read = new NpgsqlBatchCommand(_statements.Read);
        read.Parameters.Add(TransactionId(_read.TransactionId));
        read.Parameters.Add(new NpgsqlParameter<long> { NpgsqlDbType = NpgsqlDbType.Bigint, TypedValue = _read.Position });
        read.Parameters.Add(new NpgsqlParameter<int> { NpgsqlDbType = NpgsqlDbType.Integer, TypedValue = _options.BatchSize + 1 });
        batch.BatchCommands.Add(read);
        await using var reader = await batch.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, cancellationToken);

        List<(RelayedEvent, TransactionHorizonPosition)> events = [];
        while (await reader.ReadAsync(cancellationToken))
        {
            var position = new TransactionHorizonPosition(
                await reader.GetFieldValueAsync<ulong>(0, cancellationToken),
                await reader.GetFieldValueAsync<long>(1, cancellationToken));
            var organization = await reader.GetFieldValueAsync<string>(2, cancellationToken);
            var aggregateId = await reader.GetFieldValueAsync<string>(3, cancellationToken);
            var version = await reader.GetFieldValueAsync<int>(4, cancellationToken);
            events.Add((
                new RelayedEvent
                {
                    Organization = organization,
                    Subject = aggregateId,
                    AggregateVersion = version,
                    AggregateType = _aggregateType,
                    Id = await reader.GetFieldValueAsync<Guid>(5, cancellationToken),
                    Source = await reader.GetFieldValueAsync<string>(6, cancellationToken),
                    Type = await reader.GetFieldValueAsync<string>(7, cancellationToken),
                    DataContentType = await reader.GetFieldValueAsync<string>(8, cancellationToken),
                    DataSchema = await GetTextAsync(reader, 9, cancellationToken),
                    PartitionKey = await GetTextAsync(reader, 10, cancellationToken),
                    Data = await GetDataAsync(reader, 11, cancellationToken),
                    DataRef = await GetTextAsync(reader, 12, cancellationToken),
                    CorrelationId = await reader.GetFieldValueAsync<Guid?>(13, cancellationToken),
                    CausationId = await reader.GetFieldValueAsync<Guid?>(14, cancellationToken),
                    TraceParent = await GetTextAsync(reader, 15, cancellationToken),
                    TraceState = await GetTextAsync(reader, 16, cancellationToken),
                    AuthType = await reader.GetFieldValueAsync<string>(17, cancellationToken),
                    AuthId = await reader.GetFieldValueAsync<string>(18, cancellationToken),
                    Time = await reader.GetFieldValueAsync<DateTimeOffset>(19, cancellationToken),
                    RaisedAt = await reader.GetFieldValueAsync<DateTimeOffset>(20, cancellationToken),
                    RecordedAt = await reader.GetFieldValueAsync<DateTimeOffset>(21, cancellationToken),
                },
                position));
        }

        return events;
    }

    // Checks, every LockCheckInterval, that the connection still holds the lock; if not, or the check fails, the claim
    // is lost. A check skipped while a statement runs isn't needed: that statement fails on a lost connection.
    private async Task CheckLockAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        try
        {
            while (true)
            {
                await Task.Delay(_options.LockCheckInterval, _timeProvider, cancellationToken);
                if (!await _gate.WaitAsync(TimeSpan.Zero, cancellationToken))
                {
                    continue;
                }

                try
                {
                    await using var check = new NpgsqlCommand(TransactionHorizonStatements.HoldsLock, _connection);
                    check.Parameters.Add(new NpgsqlParameter<int> { TypedValue = RelayLockKey.ClassId });
                    check.Parameters.Add(new NpgsqlParameter<int> { TypedValue = _key });
                    if (await check.ExecuteScalarAsync(cancellationToken) is not true)
                    {
                        await _lost.CancelAsync();
                        return;
                    }
                }
                catch (NpgsqlException)
                {
                    // Lost before the connection is let go, as a statement that breaks it in UseConnectionAsync is.
                    await _lost.CancelAsync();
                    return;
                }
                finally
                {
                    _gate.Release();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Disposing.
        }
    }
}
