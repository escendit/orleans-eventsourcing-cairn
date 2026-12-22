// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// What the silo does when, at startup, the journal store's role has more rights than the store needs, such as
/// <c>UPDATE</c>, <c>DELETE</c>, ownership, or superuser.
/// </summary>
public enum JournalPrivilegeCheck
{
    /// <summary>
    /// Don't report it.
    /// </summary>
    Off,

    /// <summary>
    /// Log a warning, and start; the health check reports the journal as degraded.
    /// </summary>
    Warn,

    /// <summary>
    /// Stop the silo.
    /// </summary>
    Fail,
}
