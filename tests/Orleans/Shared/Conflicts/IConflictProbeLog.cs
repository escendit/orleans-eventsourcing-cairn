// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

/// <summary>
/// The event log behind the conflict probe grains: streams of events with an optimistic version check.
/// </summary>
public interface IConflictProbeLog
{
    /// <summary>
    /// Reads every event of a stream, in version order.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The events; the stream's version is their count.</returns>
    Task<IReadOnlyList<ConflictProbeEvent>> ReadAsync(string stream, CancellationToken cancellationToken);

    /// <summary>
    /// Appends events to a stream if its version is still <paramref name="expectedVersion"/>.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="expectedVersion">The version the writer read.</param>
    /// <param name="events">The events, which get versions <paramref name="expectedVersion"/> + 1 onwards.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> if appended; <see langword="false"/> on a version conflict, with nothing appended.</returns>
    Task<bool> AppendAsync(
        string stream,
        int expectedVersion,
        IReadOnlyList<ConflictProbeEvent> events,
        CancellationToken cancellationToken);
}
