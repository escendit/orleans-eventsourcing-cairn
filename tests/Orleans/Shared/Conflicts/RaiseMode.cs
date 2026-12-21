// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// How a conflict probe command raises its event.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.raise-mode")]
public enum RaiseMode
{
    /// <summary>
    /// <c>RaiseEvent</c> and <c>ConfirmEvents</c>.
    /// </summary>
    Unconditional,

    /// <summary>
    /// <c>RaiseConditionalEvent</c>, and on <see langword="false"/>, <c>RefreshNow</c> and run the command again.
    /// </summary>
    Conditional,
}
