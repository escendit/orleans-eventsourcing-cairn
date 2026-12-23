// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

using System.Diagnostics;
using System.Threading.Channels;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using global::Orleans;
using global::Orleans.Runtime;
using Microsoft.Extensions.Options;

/// <summary>
/// The silo's queue of background snapshot writes, and the writers that drain it, off the grains' schedulers.
/// </summary>
/// <remarks>
/// <para>
/// An activation that read at least <c>every</c> events queues the snapshot that heals it, and doesn't wait for it
/// (ADR 0004). The queue is bounded, so a release that changes a state, after which every stream's first activation
/// wants to write, sends the database a steady trickle, never a burst: when the queue is full, a write is dropped and
/// logged, and the aggregate's next read queues it again.
/// </para>
/// <para>
/// The writers start with the silo, at <see cref="ServiceLifecycleStage.ApplicationServices"/>, from the lifecycle,
/// so they run outside any grain's scheduler. A grain only queues a write, which never blocks. When the silo stops,
/// after its grains are deactivated, the writers drain the queue for up to
/// <see cref="EventJournalOptions.SnapshotDrainTimeout"/>; then the running writes are cancelled and what's left is
/// dropped. A snapshot is a cache: one that's lost costs a replay.
/// </para>
/// </remarks>
internal sealed class JournalSnapshotWriter : ILifecycleParticipant<ISiloLifecycle>, IDisposable
{
    private readonly EventJournalOptions _options;
    private readonly TimeProvider _time;
    private readonly JournalTelemetry _telemetry;
    private readonly Channel<QueuedSnapshot> _queue;
    private readonly CancellationTokenSource _stopping = new();
    private Task _writers = Task.CompletedTask;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalSnapshotWriter"/> class.
    /// </summary>
    /// <param name="options">The event journal's options: the queue's capacity, its writers, and the drain time.</param>
    /// <param name="time">The clock the drain time is measured on.</param>
    /// <param name="telemetry">The spans, metrics, and logs of the writes, and the queue's length.</param>
    public JournalSnapshotWriter(IOptions<EventJournalOptions> options, TimeProvider time, JournalTelemetry telemetry)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(telemetry);
        _options = options.Value;
        _time = time;
        _telemetry = telemetry;
        _queue = Channel.CreateBounded<QueuedSnapshot>(new BoundedChannelOptions(_options.SnapshotQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = _options.SnapshotWriters == 1,
            SingleWriter = false,
        });
        _telemetry.ObserveSnapshotQueue(() => _queue.Reader.Count);
    }

    /// <summary>
    /// Queues a snapshot write. It never waits: when the queue is full, or the silo has stopped, the write is
    /// dropped, logged, and done at once.
    /// </summary>
    /// <param name="store">The snapshot store to write to.</param>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="snapshot">The snapshot, its state already serialized.</param>
    /// <param name="read">The span of the read that queues it, which the write's span links to; or the default.</param>
    /// <returns>The queued write.</returns>
    public QueuedSnapshot Enqueue(
        IJournalSnapshotStore store,
        JournalStreamId stream,
        JournalSnapshot snapshot,
        ActivityContext read = default)
    {
        var queued = new QueuedSnapshot(store, stream, snapshot, read);
        if (!_queue.Writer.TryWrite(queued))
        {
            _telemetry.SnapshotWriteDropped(stream.AggregateType);
            queued.Complete(written: false);
        }

        return queued;
    }

    /// <inheritdoc />
    public void Participate(ISiloLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        lifecycle.Subscribe(
            nameof(JournalSnapshotWriter),
            ServiceLifecycleStage.ApplicationServices,
            StartAsync,
            StopAsync);
    }

    /// <summary>
    /// Starts the writers.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token of the silo's start.</param>
    /// <returns>A task that completes once they're started.</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _writers = Task.WhenAll(Enumerable.Range(0, _options.SnapshotWriters).Select(_ => WriteAsync(_stopping.Token)));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops taking writes, drains the queue for up to the drain time, then cancels the running writes and drops
    /// what's left.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token of the silo's stop.</param>
    /// <returns>A task that completes once the writers have stopped.</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.TryComplete();
        using (var drain = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            var deadline = Task.Delay(_options.SnapshotDrainTimeout, _time, drain.Token);
            if (await Task.WhenAny(_writers, deadline) != _writers)
            {
                await _stopping.CancelAsync();
            }

            await drain.CancelAsync();
        }

        await _writers;
        List<string> dropped = [];
        while (_queue.Reader.TryRead(out var queued))
        {
            queued.Complete(written: false);
            dropped.Add(queued.Stream.AggregateType);
        }

        if (dropped.Count > 0)
        {
            _telemetry.SnapshotsDroppedAtShutdown(dropped);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _stopping.Dispose();

    // One writer: one write at a time, until the queue is completed and empty, or the stop cancels it.
    private async Task WriteAsync(CancellationToken stopping)
    {
        // A background write is a trace of its own, linked to the read that queued it: not under the silo's start.
        Activity.Current = null;
        try
        {
            while (await _queue.Reader.WaitToReadAsync(stopping))
            {
                while (_queue.Reader.TryRead(out var queued))
                {
                    await WriteOneAsync(queued, stopping);
                }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // The drain time is up: what's still queued is dropped by the stop.
        }
    }

    private async Task WriteOneAsync(QueuedSnapshot queued, CancellationToken stopping)
    {
        var operation = _telemetry.StartSnapshotWrite(queued.Stream.AggregateType, SnapshotWriteReason.Read, queued.Read);
        try
        {
            await queued.Store.WriteSnapshotAsync(queued.Stream, queued.Snapshot, stopping);
        }
        catch (OperationCanceledException exception) when (stopping.IsCancellationRequested)
        {
            // The drain time is up: the write is dropped with what's still queued.
            _telemetry.FailSnapshotWrite(operation, exception, dropped: true);
            queued.Complete(written: false);
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A failed write never stops the writer: the events are stored, and the next read or command tries again.
            _telemetry.FailSnapshotWrite(operation, exception);
            queued.Complete(written: false);
            return;
        }

        _telemetry.CompleteSnapshotWrite(operation);
        queued.Complete(written: true);
    }
}
