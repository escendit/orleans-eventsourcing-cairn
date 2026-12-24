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

    /// <summary>
    /// Gets or sets a value indicating whether the journal table has the relay's schema: its <c>transaction_id</c>
    /// column and <c>_relay_idx</c> index, as from version 2. Without, it's the append path of version 1, the
    /// baseline of the relay's budget (ADR 0007).
    /// </summary>
    /// <value><see langword="true"/> with the relay's schema.</value>
    [Params(false, true)]
    public bool RelaySchema { get; set; }

    private IJournalStore Store => _store ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL, and builds a journal store as the silo's role.
    /// </summary>
    /// <returns>A task that completes when the journal is ready.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        if (!RelaySchema)
        {
            await _journal.DropRelaySchemaAsync(CancellationToken.None);
        }

        _store = _journal.CreateSiloStore();
    }

    /// <summary>
    /// Appends one batch of new events at the end of the stream.
    /// </summary>
    /// <returns>A task that completes when the batch is stored.</returns>
    [Benchmark]
    public async Task AppendAsync()
    {
        var events = JournalSeeder.CreateEvents(LedgerRegistration.PostedType, BatchSize);
        if (!await Store.AppendAsync(JournalSeeder.Stream(AggregateId), _version, events, CancellationToken.None))
        {
            throw new InvalidOperationException($"The append at version {_version} conflicted.");
        }

        _version += BatchSize;
    }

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
}
