// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Append throughput of the journal store alone: one write of <see cref="BatchSize"/> events to the end of a stream,
/// as the silo's role. Each result is per write; divide by the batch size for the cost per event.
/// </summary>
/// <remarks>
/// <see cref="AppendWithoutRelaySchemaAsync"/>, the baseline, appends to a table that isn't opted in to the relay,
/// without its <c>transaction_id</c> column and <c>_relay_idx</c> index: the append path of version 1, and of every
/// aggregate type that isn't relayed, the baseline of the relay's budget (ADR 0007, ADR 0009).
/// <see cref="AppendAsync"/> appends to the table opted in with <c>Create.RelaySource</c>, so the ratio is the
/// budget's.
/// </remarks>
[MemoryDiagnoser]
public class StoreAppendBenchmarks
{
    private const string AggregateId = "ledger-store-append";

    private BenchmarkJournal? _journal;
    private IJournalStore? _store;
    private int _version;

    /// <summary>
    /// Gets or sets the number of events per write.
    /// </summary>
    /// <value>The number of events.</value>
    [Params(1, 10, 100)]
    public int BatchSize { get; set; }

    private IJournalStore Store => _store ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL, and builds a journal store as the silo's role, on the table opted in to the relay.
    /// </summary>
    /// <returns>A task that completes when the journal is ready.</returns>
    [GlobalSetup(Target = nameof(AppendAsync))]
    public Task SetUpAsync() => SetUpAsync(relaySchema: true);

    /// <summary>
    /// Starts PostgreSQL, and builds a journal store as the silo's role, on the table without the relay's schema.
    /// </summary>
    /// <returns>A task that completes when the journal is ready.</returns>
    [GlobalSetup(Target = nameof(AppendWithoutRelaySchemaAsync))]
    public Task SetUpWithoutRelaySchemaAsync() => SetUpAsync(relaySchema: false);

    /// <summary>
    /// Appends one batch of new events at the end of the stream, without the relay's schema, as version 1 did.
    /// </summary>
    /// <returns>A task that completes when the batch is stored.</returns>
    [Benchmark(Baseline = true)]
    public Task AppendWithoutRelaySchemaAsync() => AppendBatchAsync();

    /// <summary>
    /// Appends one batch of new events at the end of the stream, with the relay's schema.
    /// </summary>
    /// <returns>A task that completes when the batch is stored.</returns>
    [Benchmark]
    public Task AppendAsync() => AppendBatchAsync();

    /// <summary>
    /// Stops PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when it's stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }

    private async Task SetUpAsync(bool relaySchema)
    {
        _journal = await BenchmarkJournal.StartAsync(relaySchema, CancellationToken.None);

        _store = _journal.CreateSiloStore();
    }

    private async Task AppendBatchAsync()
    {
        var events = JournalSeeder.CreateEvents(LedgerRegistration.PostedType, BatchSize);
        if (!await Store.AppendAsync(JournalSeeder.Stream(AggregateId), _version, events, CancellationToken.None))
        {
            throw new InvalidOperationException($"The append at version {_version} conflicted.");
        }

        _version += BatchSize;
    }
}
