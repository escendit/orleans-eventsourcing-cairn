// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// Upcasting in context: activating a grain on a stream of events stored at an older major, which every read
/// upcasts, against a stream of the current major. The events are the same size in each.
/// </summary>
[MemoryDiagnoser]
public class UpcastingActivationBenchmarks
{
    private ColdActivation? _activation;

    /// <summary>
    /// Gets or sets the number of upcaster steps from the stored major to the current one: 0, 1, or 3.
    /// </summary>
    /// <value>The number of steps.</value>
    [Params(0, 1, 3)]
    public int Steps { get; set; }

    /// <summary>
    /// Gets or sets the number of events in the stream.
    /// </summary>
    /// <value>The number of events.</value>
    [Params(1_000)]
    public int Events { get; set; }

    private ColdActivation Activation => _activation ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and a silo, and seeds the stream with events of the major <see cref="Steps"/> from the
    /// current one.
    /// </summary>
    /// <returns>A task that completes when the stream is seeded.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        var storedType = Steps switch
        {
            0 => LedgerRegistration.PostedType,
            1 => LedgerRegistration.NotedV1Type,
            3 => LedgerRegistration.MovedV1Type,
            _ => throw new InvalidOperationException($"No event type is {Steps} steps from its current major."),
        };
        _activation = await ColdActivation.StartAsync(storedType, Events, CancellationToken.None);
    }

    /// <summary>
    /// Deactivates the grain before each cold call.
    /// </summary>
    /// <remarks>
    /// BenchmarkDotNet only runs a <see langword="void"/> iteration setup, so this one waits for the deactivation, as
    /// BenchmarkDotNet itself waits for an asynchronous global setup. It runs on BenchmarkDotNet's thread, outside the
    /// measured call and outside the Orleans scheduler.
    /// </remarks>
    [IterationSetup]
    public void Deactivate() => Activation.DeactivateAsync(CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>
    /// Calls the deactivated grain: the call, and the activation that reads, upcasts, and folds the stream.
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
