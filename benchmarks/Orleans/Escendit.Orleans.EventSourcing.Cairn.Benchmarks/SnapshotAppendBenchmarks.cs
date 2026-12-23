// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// What a snapshot write adds to a command: one event per command, without snapshots, and with a snapshot after
/// every command (<c>every: 1</c>), which the command awaits.
/// </summary>
/// <remarks>
/// With the default <c>every</c> of 1,000, one command in 1,000 pays the difference. The stream grows through the run,
/// as in <see cref="GrainAppendBenchmarks"/>; the state, a count and a sum, stays the same size.
/// </remarks>
[MemoryDiagnoser]
public class SnapshotAppendBenchmarks
{
    private const string AggregateId = "ledger-snapshot-append";

    private BenchmarkJournal? _journal;
    private LedgerSilo? _silo;

    /// <summary>
    /// Gets or sets a value indicating whether each command writes a snapshot.
    /// </summary>
    /// <value><see langword="true"/> for a snapshot after every command.</value>
    [Params(false, true)]
    public bool Snapshots { get; set; }

    private LedgerSilo Silo => _silo ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL and the silo, and activates the grain.
    /// </summary>
    /// <returns>A task that completes when the setup is done.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        _silo = Snapshots
            ? await LedgerSilo.StartAsync(
                _journal,
                aggregate => LedgerRegistration.ConfigureWithSnapshots(aggregate, every: 1),
                null,
                CancellationToken.None)
            : await LedgerSilo.StartAsync(_journal, CancellationToken.None);
        await _silo.Ledger(AggregateId).GetConfirmedVersion(CancellationToken.None);
    }

    /// <summary>
    /// One command that raises one event: with <see cref="Snapshots"/>, it also writes a snapshot before it returns.
    /// </summary>
    /// <returns>A task that completes when the command is confirmed.</returns>
    [Benchmark]
    public Task PostAsync()
    {
        JournalRequestContext.SetActor("app_user", "user-01");
        return Silo.Ledger(AggregateId).Post(1, CancellationToken.None);
    }

    /// <summary>
    /// Stops the silo and PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when everything is stopped.</returns>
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
