// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Appends an aggregate's events to the journal with optimistic concurrency, and reads them back.
/// </summary>
/// <remarks>
/// Grain code never calls the store directly; the log-consistency provider does.
/// </remarks>
public interface IJournalStore
{
    /// <summary>
    /// Appends events to an aggregate's stream, all of them or none, as versions
    /// <paramref name="expectedVersion"/> + 1 and on.
    /// </summary>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="expectedVersion">The aggregate's current version: 0 for a new aggregate.</param>
    /// <param name="events">The events, in order. At least one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <see langword="true"/> if every event was appended; <see langword="false"/> if another writer appended at one
    /// of these versions first (a conflict), in which case nothing was appended.
    /// </returns>
    /// <exception cref="ArgumentException">The stream, the version, or an event is invalid.</exception>
    Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads every event of an aggregate's stream, in version order, as they arrive from the journal.
    /// </summary>
    /// <param name="stream">The aggregate's stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The events, from version 1; none for an aggregate with no events.</returns>
    /// <exception cref="ArgumentException">The stream is invalid.</exception>
    IAsyncEnumerable<RecordedJournalEvent> ReadAsync(JournalStreamId stream, CancellationToken cancellationToken);
}
