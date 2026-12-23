// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks;

using BenchmarkDotNet.Attributes;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;

/// <summary>
/// What reading and writing a snapshot costs at the store, as the silo's role, by the size of the state's JSON: the
/// ledger's own small state, and two large ones.
/// </summary>
/// <remarks>
/// The read is <see cref="IJournalSnapshotStore.ReadSnapshotAsync"/> of a usable snapshot: the snapshot row and the
/// journal row at its version, looked up by primary key, and the data sent back. Deserializing it isn't included: it
/// depends on the state's type, and <see cref="SnapshotActivationBenchmarks"/> includes the ledger's. Each write
/// replaces the stored row: it alternates the state hash, as a write of another build's state does.
/// </remarks>
[MemoryDiagnoser]
public class SnapshotStoreBenchmarks
{
    private const string ReadId = "ledger-snapshot-read";
    private const string WriteId = "ledger-snapshot-write";

    private readonly string _hash = StateContractHash.Compute(LedgerJson.Default.LedgerState);
    private BenchmarkJournal? _journal;
    private IJournalSnapshotStore? _store;
    private JournalSnapshot? _snapshot;
    private int _writes;

    /// <summary>
    /// Gets or sets the size of the state's JSON, in bytes: about 25 for the ledger's state, or about the number
    /// given for a large state.
    /// </summary>
    /// <value>The size.</value>
    [Params(25, 65_536, 1_048_576)]
    public int StateBytes { get; set; }

    private IJournalSnapshotStore Store => _store ?? throw new InvalidOperationException("Not set up.");

    private JournalSnapshot Snapshot => _snapshot ?? throw new InvalidOperationException("Not set up.");

    /// <summary>
    /// Starts PostgreSQL, and seeds an event and a snapshot of the given size in each of two streams.
    /// </summary>
    /// <returns>A task that completes when the setup is done.</returns>
    [GlobalSetup]
    public async Task SetUpAsync()
    {
        _journal = await BenchmarkJournal.StartAsync(CancellationToken.None);
        _store = _journal.CreateSiloSnapshotStore();
        _snapshot = JournalSeeder.Snapshot(1, new LedgerState { Count = 1, Total = 1 }) with
        {
            Data = SnapshotData.Create(StateBytes),
        };
        foreach (var aggregateId in new[] { ReadId, WriteId })
        {
            await JournalSeeder.SeedAsync(_journal.Store, aggregateId, LedgerRegistration.PostedType, 1, CancellationToken.None);
            await _journal.SnapshotStore.WriteSnapshotAsync(JournalSeeder.Stream(aggregateId), Snapshot, CancellationToken.None);
        }
    }

    /// <summary>
    /// Reads the usable snapshot of a stream.
    /// </summary>
    /// <returns>The read.</returns>
    [Benchmark]
    public async Task<JournalSnapshotRead> ReadAsync()
    {
        var read = await Store.ReadSnapshotAsync(JournalSeeder.Stream(ReadId), 1, _hash, CancellationToken.None);
        return read.Status == JournalSnapshotStatus.Usable
            ? read
            : throw new InvalidOperationException($"The snapshot isn't usable: {read.Status}.");
    }

    /// <summary>
    /// Writes a snapshot of a stream, replacing the stored one.
    /// </summary>
    /// <returns>A task that completes when the snapshot is written.</returns>
    [Benchmark]
    public Task WriteAsync() =>
        Store.WriteSnapshotAsync(
            JournalSeeder.Stream(WriteId),
            Snapshot with { StateHash = ++_writes % 2 == 0 ? "even" : "odd" },
            CancellationToken.None);

    /// <summary>
    /// Stops PostgreSQL.
    /// </summary>
    /// <returns>A task that completes when everything is stopped.</returns>
    [GlobalCleanup]
    public async Task CleanUpAsync()
    {
        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }
}
