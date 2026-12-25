// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

/// <summary>
/// Relay throughput: a relay, as an application adds it, publishes a journal of <see cref="Events"/> events from its
/// first checkpoint, through the transaction horizon, as the relay's role, to a publisher that takes every batch at
/// once. One operation is the whole journal; divide by <see cref="Events"/> for the cost per event.
/// </summary>
/// <remarks>
/// Each operation starts the relay, which runs its startup checks and claims the partition first, and stops it once
/// every event is published and its checkpoint is at the last one. The iteration setup deletes the checkpoint, outside
/// the measured time.
/// </remarks>
[InvocationCount(1)]
[WarmupCount(1)]
[IterationCount(10)]
public class RelayThroughputBenchmarks
{
    /// <summary>
    /// The number of events in the journal.
    /// </summary>
    public const int Events = 10_000;

    private const int Streams = 100;
    private const string Relay = "ledger-to-nowhere";
    private const string NotSetUp = "Not set up.";

    // Whether the relay's checkpoint is at the journal's last event, in the order the relay reads it.
    private const string AtTheEnd =
        $"""
        SELECT EXISTS (
            SELECT 1 FROM relays.checkpoints
            WHERE relay = '{Relay}'
              AND (transaction_id, position) = (
                  SELECT transaction_id, position FROM journals.bench_ledger
                  ORDER BY transaction_id DESC, position DESC LIMIT 1))
        """;

    private BenchmarkJournal? _journal;
    private NpgsqlDataSource? _relayDataSource;
    private ServiceProvider? _services;
    private CountingPublisher? _publisher;

    /// <summary>
    /// Gets or sets the most events one read returns.
    /// </summary>
    /// <value>The batch size; 100 by default.</value>
    [Params(100, 1_000)]
    public int BatchSize { get; set; }

    private BenchmarkJournal Journal => _journal ?? throw new InvalidOperationException(NotSetUp);

    /// <summary>
    /// Starts PostgreSQL, and seeds the journal.
    /// </summary>
    /// <returns>A task that completes when the journal is seeded.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        for (var stream = 0; stream < Streams; stream++)
        {
            await JournalSeeder.SeedAsync(
                _journal.Store,
                $"ledger-relay-{stream:D3}",
                LedgerRegistration.PostedType,
                Events / Streams,
                CancellationToken.None);
        }

        _relayDataSource = _journal.CreateRelayDataSource();
    }

    /// <summary>
    /// Deletes the relay's checkpoint, and builds a relay with a publisher of its own.
    /// </summary>
    [IterationSetup]
    public void SetUpIteration()
    {
        Journal.ExecuteAsync("DELETE FROM relays.checkpoints", CancellationToken.None).GetAwaiter().GetResult();
        _publisher = new CountingPublisher(Events);
        var publisher = _publisher;
        _services = new ServiceCollection()
            .AddKeyedSingleton("relay-db", _relayDataSource ?? throw new InvalidOperationException(NotSetUp))
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => publisher)
                .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon(options =>
                    options.BatchSize = BatchSize)))
            .BuildServiceProvider();
    }

    /// <summary>
    /// Starts the relay, and stops it once it has published every event and saved its checkpoint at the last one.
    /// </summary>
    /// <returns>A task that completes when the relay is stopped.</returns>
    [Benchmark]
    public async Task RelayAsync()
    {
        var services = _services ?? throw new InvalidOperationException(NotSetUp);
        var publisher = _publisher ?? throw new InvalidOperationException(NotSetUp);
        var relay = services.GetServices<IHostedService>().Single();
        await relay.StartAsync(CancellationToken.None);
        await publisher.Completed;

        // The relay saves the last batch's checkpoint after its publish: stopping now could cancel it. Asked without a
        // delay, so the wait ends at most one round trip after the save.
        bool atTheEnd;
        do
        {
            atTheEnd = await Journal.QueryAsync(AtTheEnd, CancellationToken.None);
        }
        while (!atTheEnd);

        await relay.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// Disposes the iteration's relay.
    /// </summary>
    [IterationCleanup]
    public void CleanUpIteration() => _services?.Dispose();

    /// <summary>
    /// Stops PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when it's stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_relayDataSource is not null)
        {
            await _relayDataSource.DisposeAsync();
        }

        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }
}
