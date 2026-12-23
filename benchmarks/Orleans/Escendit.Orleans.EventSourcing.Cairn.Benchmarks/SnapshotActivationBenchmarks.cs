// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// How long an activation takes with and without a snapshot: every event read, a snapshot at the last version, or a
/// snapshot as far back as the default <c>every</c> allows.
/// </summary>
/// <remarks>
/// One invocation per iteration, as in <see cref="ActivationBenchmarks"/>: the grain is deactivated in the iteration
/// setup, outside the measured time. No activation here writes a snapshot: with one, fewer than <c>every</c> events
/// are read after it, and without one, the aggregate takes none.
/// </remarks>
[MemoryDiagnoser]
[InvocationCount(1)]
public class SnapshotActivationBenchmarks
{
    // The most events the default every of 1,000 leaves after a snapshot.
    private const int MostEventsAfter = JournalAggregateBuilder.DefaultSnapshotEvery - 1;

    private ColdActivation? _activation;

    /// <summary>
    /// Gets or sets the number of events in the stream.
    /// </summary>
    /// <value>The number of events.</value>
    [Params(1_000, 10_000)]
    public int Events { get; set; }

    /// <summary>
    /// Gets or sets where the activation starts reading.
    /// </summary>
    /// <value>The start.</value>
    [Params(SnapshotStart.Journal, SnapshotStart.Snapshot, SnapshotStart.Behind)]
    public SnapshotStart Start { get; set; }

    private ColdActivation Activation => _activation ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and the silo, and seeds the stream and its snapshot.
    /// </summary>
    /// <returns>A task that completes when the setup is done.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        int? snapshotVersion = Start switch
        {
            SnapshotStart.Snapshot => Events,
            SnapshotStart.Behind => Events - MostEventsAfter,
            _ => null,
        };
        _activation = await ColdActivation.StartAsync(
            LedgerRegistration.PostedType,
            Events,
            snapshotVersion,
            CancellationToken.None);
    }

    /// <summary>
    /// Deactivates the grain, so the next call activates it.
    /// </summary>
    [IterationSetup]
    public void Deactivate() => Activation.DeactivateAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// A call on the deactivated grain: it activates, and reads its snapshot, if any, and the events after it.
    /// </summary>
    /// <returns>The grain's version.</returns>
    [Benchmark]
    public Task<int> ColdCall() => Activation.ActivateAsync(CancellationToken.None);

    /// <summary>
    /// Stops the silo and PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when everything is stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_activation is not null)
        {
            await _activation.DisposeAsync();
        }
    }
}
