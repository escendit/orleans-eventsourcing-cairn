// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

/// <summary>
/// Whether the journal validation has run, and passed.
/// </summary>
internal enum JournalValidationStatus
{
    /// <summary>
    /// It hasn't run yet.
    /// </summary>
    Pending,

    /// <summary>
    /// The journal can serve the silo, perhaps with warnings.
    /// </summary>
    Passed,

    /// <summary>
    /// The journal can't serve the silo, which stopped.
    /// </summary>
    Failed,
}
