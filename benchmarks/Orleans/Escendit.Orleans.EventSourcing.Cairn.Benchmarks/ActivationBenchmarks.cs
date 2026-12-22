// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// Activation time against journal length: a call on a deactivated grain, which reads and folds its whole stream, as
/// every activation does while Cairn has no snapshots. A call on the active grain is the baseline.
/// </summary>
[MemoryDiagnoser]
public class ActivationBenchmarks
{
    private ColdActivation? _activation;

    /// <summary>
    /// Gets or sets the number of events in the stream.
    /// </summary>
    /// <value>The number of events.</value>
    [Params(10, 100, 1_000, 10_000)]
    public int Events { get; set; }

    private ColdActivation Activation => _activation ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and a silo, and seeds the stream with current events.
    /// </summary>
    /// <returns>A task that completes when the stream is seeded.</returns>
    [GlobalSetup]
    public async Task SetUpAsync() =>
        _activation = await ColdActivation.StartAsync(LedgerRegistration.PostedType, Events, CancellationToken.None);

    /// <summary>
    /// Deactivates the grain before each cold call.
    /// </summary>
    /// <remarks>
    /// BenchmarkDotNet only runs a <see langword="void"/> iteration setup, so this one waits for the deactivation, as
    /// BenchmarkDotNet itself waits for an asynchronous global setup. It runs on BenchmarkDotNet's thread, outside the
    /// measured call and outside the Orleans scheduler.
    /// </remarks>
    [IterationSetup(Target = nameof(ColdCall))]
    public void Deactivate() => Activation.DeactivateAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Calls the active grain: the call's own cost.
    /// </summary>
    /// <returns>The grain's version.</returns>
    [Benchmark(Baseline = true)]
    public Task<int> WarmCall() => Activation.ActivateAsync(CancellationToken.None);

    /// <summary>
    /// Calls the deactivated grain: the call, and the activation that reads and folds the stream.
    /// </summary>
    /// <returns>The grain's version.</returns>
    [Benchmark]
    public Task<int> ColdCall() => Activation.ActivateAsync(CancellationToken.None);

    /// <summary>
    /// Stops the silo and PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when they're stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_activation is not null)
        {
            await _activation.DisposeAsync();
        }
    }
}
