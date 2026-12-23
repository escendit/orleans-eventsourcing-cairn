// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// The silo's queue of background snapshot writes under a replay wave, as after a release that changes the state:
/// many streams of 1,000 events, none with a usable snapshot, activated at once. Each activation replays its stream
/// and queues a snapshot write.
/// </summary>
/// <remarks>
/// <para>
/// One wave per iteration: the iteration setup deactivates every grain and deletes every snapshot, outside the
/// measured time. <see cref="Activate"/> measures the activations alone, and <see cref="ActivateAndDrain"/> until every
/// queued write is written or dropped. The writes are counted from the silo's <c>cairn.snapshot.writes</c> metric, and
/// the number dropped is written to the log after the run.
/// </para>
/// <para>
/// A wave takes seconds, so this class runs fewer iterations than the default job.
/// </para>
/// </remarks>
[InvocationCount(1)]
[WarmupCount(1)]
[IterationCount(10)]
public class SnapshotQueueBenchmarks : IDisposable
{
    private const int Streams = 200;
    private const int EventsPerStream = 1_000;

    private BenchmarkJournal? _journal;
    private LedgerSilo? _silo;
    private SnapshotWriteCounter? _writes;
    private int _waves;
    private int _queued;
    private int _dropped;

    /// <summary>
    /// Gets or sets the number of writers that drain the queue.
    /// </summary>
    /// <value>The number of writers; 2 by default.</value>
    [Params(1, 2, 4)]
    public int SnapshotWriters { get; set; }

    /// <summary>
    /// Gets or sets the queue's capacity.
    /// </summary>
    /// <value>The capacity; 1,024 by default.</value>
    [Params(64, 1_024)]
    public int SnapshotQueueCapacity { get; set; }

    private LedgerSilo Silo => _silo ?? throw new InvalidOperationException("Not set up.");

    private SnapshotWriteCounter Writes => _writes ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and the silo, seeds the streams, and runs a first wave, so every grain is active.
    /// </summary>
    /// <returns>A task that completes when the setup is done.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        for (var stream = 0; stream < Streams; stream++)
        {
            await JournalSeeder.SeedAsync(
                _journal.Store,
                AggregateId(stream),
                LedgerRegistration.PostedType,
                EventsPerStream,
                CancellationToken.None);
        }

        _silo = await LedgerSilo.StartAsync(
            _journal,
            aggregate => LedgerRegistration.ConfigureWithSnapshots(aggregate, JournalAggregateBuilder.DefaultSnapshotEvery),
            options =>
            {
                options.SnapshotWriters = SnapshotWriters;
                options.SnapshotQueueCapacity = SnapshotQueueCapacity;
            },
            CancellationToken.None);
        _writes = new SnapshotWriteCounter(_silo);
        Writes.Expect(Streams);
        await ActivateAndDrain();
    }

    /// <summary>
    /// Deactivates every grain, and deletes every snapshot, so the next wave replays every stream.
    /// </summary>
    [IterationSetup]
    public void Reset() => ResetAsync().GetAwaiter().GetResult();

    /// <summary>
    /// Activates every grain at once. Each replays its stream and queues a snapshot write, which isn't waited for.
    /// </summary>
    /// <returns>A task that completes when every grain is active.</returns>
    [Benchmark]
    public Task Activate() => ActivateAllAsync();

    /// <summary>
    /// Activates every grain at once, and waits until every snapshot write they queued is written or dropped.
    /// </summary>
    /// <returns>A task that completes when the queue is drained.</returns>
    [Benchmark]
    public async Task ActivateAndDrain()
    {
        await ActivateAllAsync();
        await Writes.WaitAsync(CancellationToken.None);
    }

    /// <summary>
    /// Waits until the wave's writes are done, and adds them to the run's counts.
    /// </summary>
    [IterationCleanup]
    public void Drain()
    {
        Writes.WaitAsync(CancellationToken.None).GetAwaiter().GetResult();
        _waves++;
        _queued += Writes.Written + Writes.Failed + Writes.Dropped;
        _dropped += Writes.Dropped;
    }

    /// <summary>
    /// Writes the number of writes dropped to the log, and stops the silo and PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when everything is stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        Console.WriteLine(
            $"// Snapshot queue: {SnapshotWriters} writer(s), capacity {SnapshotQueueCapacity}: {_dropped} of {_queued} "
            + $"background write(s) dropped over {_waves} wave(s) of {Streams} stream(s).");
        if (_silo is not null)
        {
            await _silo.DisposeAsync();
        }

        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Disposes the counter of snapshot writes.
    /// </summary>
    /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _writes?.Dispose();
        }
    }

    private static string AggregateId(int stream) => $"ledger-wave-{stream:D4}";

    private async Task ResetAsync()
    {
        await Task.WhenAll(Enumerable.Range(0, Streams)
            .Select(stream => Silo.DeactivateAsync(AggregateId(stream), CancellationToken.None)));
        await _journal!.ExecuteAsync("DELETE FROM snapshots.bench_ledger", CancellationToken.None);
        Writes.Expect(Streams);
    }

    private async Task ActivateAllAsync()
    {
        var versions = await Task.WhenAll(Enumerable.Range(0, Streams)
            .Select(stream => Silo.Ledger(AggregateId(stream)).GetConfirmedVersion(CancellationToken.None)));
        if (versions.Any(version => version != EventsPerStream))
        {
            throw new InvalidOperationException($"A grain didn't activate at version {EventsPerStream}.");
        }
    }
}
