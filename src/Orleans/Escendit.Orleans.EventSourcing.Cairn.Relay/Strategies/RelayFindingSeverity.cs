// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// How much a startup finding matters to the relay.
/// </summary>
public enum RelayFindingSeverity
{
    /// <summary>
    /// The relay works, but not as well, such as without an index it reads by.
    /// </summary>
    Warning = 0,

    /// <summary>
    /// The relay can't work, or would relay wrongly: it publishes nothing while one is found.
    /// </summary>
    Error = 1,
}
