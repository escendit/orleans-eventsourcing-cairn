// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// A snapshot store whose snapshot reads and writes fail with the error it was given, as when its table can't be
/// reached, while its events are read from an in-memory store.
/// </summary>
/// <param name="events">The store the events are read from.</param>
/// <param name="error">The error.</param>
internal sealed class FailingSnapshotStore(InMemoryJournalStore events, Exception error) : IJournalSnapshotStore
{
    /// <summary>
    /// Gets the number of snapshot writes the store was asked for.
    /// </summary>
    /// <value>The number of writes.</value>
    public int Writes { get; private set; }

    /// <inheritdoc />
    public Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken) =>
        Task.FromException<JournalSnapshotRead>(error);

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken) =>
        events.ReadAfterAsync(stream, version, cancellationToken);

    /// <inheritdoc />
    public Task<bool> WriteSnapshotAsync(
        JournalStreamId stream,
        JournalSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        Writes++;
        return Task.FromException<bool>(error);
    }
}
