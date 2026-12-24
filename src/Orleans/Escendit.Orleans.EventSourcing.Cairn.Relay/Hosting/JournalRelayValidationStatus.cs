// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

/// <summary>
/// Where a relay's startup checks are.
/// </summary>
internal enum JournalRelayValidationStatus
{
    /// <summary>
    /// They haven't finished yet.
    /// </summary>
    Pending,

    /// <summary>
    /// They found no error, and the relay relays.
    /// </summary>
    Passed,

    /// <summary>
    /// They found an error, or couldn't run, and the relay publishes nothing; it checks again later.
    /// </summary>
    Failed,
}
