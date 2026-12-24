// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

/// <summary>
/// Append throughput through a grain: one command on an active grain that raises <see cref="BatchSize"/> events, with
/// one conditional raise and one append. It includes the Orleans call, the ids and times, the serialization, and the
/// confirmation. Each result is per command; divide by the batch size for the cost per event.
/// </summary>
[MemoryDiagnoser]
public class GrainAppendBenchmarks
{
    private const string AggregateId = "ledger-grain-append";

    private BenchmarkJournal? _journal;
    private LedgerSilo? _silo;

    /// <summary>
    /// Gets or sets the number of events per command.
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

    private LedgerSilo Silo => _silo ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and a silo, and activates the grain.
    /// </summary>
    /// <returns>A task that completes when the grain is active.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        if (!RelaySchema)
        {
            await _journal.DropRelaySchemaAsync(CancellationToken.None);
        }

        _silo = await LedgerSilo.StartAsync(_journal, CancellationToken.None);
        await _silo.Ledger(AggregateId).GetConfirmedVersion(CancellationToken.None);
    }

    /// <summary>
    /// Runs one command that raises a batch of events, as an actor.
    /// </summary>
    /// <returns>A task that completes when the batch is stored.</returns>
    [Benchmark]
    public Task PostAsync()
    {
        JournalRequestContext.SetActor("app_user", "user-01");
        return Silo.Ledger(AggregateId).Post(BatchSize, CancellationToken.None);
    }

    /// <summary>
    /// Stops the silo and PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when they're stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_silo is not null)
        {
            await _silo.DisposeAsync();
        }

        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }
}
