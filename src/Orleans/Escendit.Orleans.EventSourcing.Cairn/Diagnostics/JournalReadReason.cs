// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

/// <summary>
/// Why an aggregate's state is read from the journal.
/// </summary>
internal enum JournalReadReason
{
    /// <summary>
    /// The activation loads its state: the reads until the state was first loaded.
    /// </summary>
    Activation,

    /// <summary>
    /// The activation reloads its state, such as after an append lost a conflict.
    /// </summary>
    Reload,
}
