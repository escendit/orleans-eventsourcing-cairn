// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Reads and writes an aggregate's snapshot, the cache of its confirmed state, and reads its events after it.
/// </summary>
/// <remarks>
/// <para>
/// A snapshot is never the source of truth: a stream with no usable snapshot is read from its first event. A store
/// keeps one snapshot per stream, and writes it only if the stream's event at its version is stored.
/// </para>
/// <para>
/// Grain code never calls the store directly; <see cref="JournaledAggregate{TState, TEvent}"/> does, for an
/// aggregate type with snapshots on.
/// </para>
/// </remarks>
public interface IJournalSnapshotStore
{
    /// <summary>
    /// Reads a stream's snapshot, if it's of the given state and at an event that's still stored.
    /// </summary>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="stateVersion">The build's state version.</param>
    /// <param name="stateHash">The build's state hash.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The snapshot, with <see cref="JournalSnapshotStatus.Usable"/>; or why there's none to read.
    /// </returns>
    /// <exception cref="ArgumentException">The stream is invalid.</exception>
    Task<JournalSnapshotRead> ReadSnapshotAsync(
        JournalStreamId stream,
        int stateVersion,
        string stateHash,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the events of an aggregate's stream after a version, in version order, as they arrive from the journal.
    /// </summary>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="version">The version to read after: 0 for every event.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The events, from <paramref name="version"/> + 1; none if there are none after it.</returns>
    /// <exception cref="ArgumentException">The stream is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version"/> is negative.</exception>
    IAsyncEnumerable<RecordedJournalEvent> ReadAfterAsync(
        JournalStreamId stream,
        int version,
        CancellationToken cancellationToken);

    /// <summary>
    /// Writes a stream's snapshot, replacing the stored one if it's at an earlier version, or of another state.
    /// </summary>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="snapshot">The snapshot.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <see langword="true"/> if it was written; <see langword="false"/> if the stream has no event at its version,
    /// or the stored snapshot of the same state is at this version or later. Nothing was written then.
    /// </returns>
    /// <exception cref="ArgumentException">The stream or the snapshot is invalid.</exception>
    Task<bool> WriteSnapshotAsync(JournalStreamId stream, JournalSnapshot snapshot, CancellationToken cancellationToken);
}
