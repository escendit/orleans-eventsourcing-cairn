// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

/// <summary>
/// How a read of an aggregate's snapshot ended: used, or why it was ignored.
/// </summary>
internal enum SnapshotReadOutcome
{
    /// <summary>
    /// The snapshot is the state the read starts from.
    /// </summary>
    Used,

    /// <summary>
    /// The stream has no snapshot.
    /// </summary>
    Missing,

    /// <summary>
    /// The snapshot was written with another state version or state hash: by another build's state.
    /// </summary>
    StateMismatch,

    /// <summary>
    /// The event the snapshot was taken at isn't stored, or isn't the one it was taken at.
    /// </summary>
    EventMismatch,

    /// <summary>
    /// The snapshot's data isn't a state of the build.
    /// </summary>
    Unreadable,

    /// <summary>
    /// The snapshot store failed to answer.
    /// </summary>
    Failed,

    /// <summary>
    /// The read was cancelled before the snapshot store answered, so the read fails with it.
    /// </summary>
    Cancelled,
}
