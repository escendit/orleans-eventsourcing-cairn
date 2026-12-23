// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A snapshot store whose first writes fail, as when its database is briefly unavailable, and that passes every other
/// call to an in-memory store.
/// </summary>
/// <param name="store">The store the other calls go to.</param>
/// <param name="failingWrites">How many writes fail before the rest go through.</param>
internal sealed class FlakySnapshotStore(InMemoryJournalStore store, int failingWrites) : IJournalSnapshotStore
{
    private int _failures = failingWrites;

    /// <inheritdoc />
    public Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken) =>
        store.ReadSnapshotAsync(stream, stateVersion, stateHash, cancellationToken);

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken) =>
        store.ReadAfterAsync(stream, version, cancellationToken);

    /// <inheritdoc />
    public Task<bool> WriteSnapshotAsync(
        JournalStreamId stream,
        JournalSnapshot snapshot,
        CancellationToken cancellationToken) =>
        Interlocked.Decrement(ref _failures) >= 0
            ? Task.FromException<bool>(new TimeoutException("The snapshot write timed out."))
            : store.WriteSnapshotAsync(stream, snapshot, cancellationToken);
}
