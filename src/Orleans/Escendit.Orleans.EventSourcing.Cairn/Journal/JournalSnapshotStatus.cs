// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Whether a stream's stored snapshot may be read, and why not.
/// </summary>
public enum JournalSnapshotStatus
{
    /// <summary>
    /// The snapshot is of the build's state, at an event that's still stored: it may be read.
    /// </summary>
    Usable,

    /// <summary>
    /// The stream has no snapshot.
    /// </summary>
    Missing,

    /// <summary>
    /// The snapshot was written with another state version or state hash: by another build's state.
    /// </summary>
    StateMismatch,

    /// <summary>
    /// The event the snapshot was taken at isn't stored any more, or is another event: the stream was erased, and
    /// perhaps written again.
    /// </summary>
    EventMismatch,
}
