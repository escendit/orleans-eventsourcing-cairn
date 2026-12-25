// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// What a strategy's startup checks do when the relay's role has more rights than the relay needs, such as
/// <c>INSERT</c> on a journal table, ownership, or superuser.
/// </summary>
public enum RelayPrivilegeCheck
{
    /// <summary>
    /// Don't report it.
    /// </summary>
    Off = 0,

    /// <summary>
    /// Report it as a <see cref="RelayFindingSeverity.Warning"/>: the relay publishes, and its health check reports it
    /// as degraded.
    /// </summary>
    Warn = 1,

    /// <summary>
    /// Report it as a <see cref="RelayFindingSeverity.Error"/>: the relay publishes nothing while it holds them.
    /// </summary>
    Fail = 2,
}
