// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

/// <summary>
/// Why a snapshot is written.
/// </summary>
internal enum SnapshotWriteReason
{
    /// <summary>
    /// A command brought the aggregate <c>every</c> events past its last snapshot. The write is awaited.
    /// </summary>
    Command,

    /// <summary>
    /// The grain asked for it, with <c>TakeSnapshot()</c>. The write is awaited.
    /// </summary>
    Request,

    /// <summary>
    /// A read replayed at least <c>every</c> events. The write is queued, and runs in the background.
    /// </summary>
    Read,
}
