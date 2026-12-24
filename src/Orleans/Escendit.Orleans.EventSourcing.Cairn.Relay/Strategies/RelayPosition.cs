// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

using System.Diagnostics.CodeAnalysis;

/// <summary>
/// Where a batch ends in its partition. Only its strategy reads it: the relay only hands it back, in
/// <see cref="IRelayClaim.AcknowledgeAsync"/>.
/// </summary>
[SuppressMessage(
    "Minor Code Smell",
    "S2094:Classes should not be empty",
    Justification = "Deliberate: an opaque base each strategy derives its own position from; the relay never reads one, and an abstract class, unlike an interface, keeps it a type the strategies own.")]
public abstract class RelayPosition
{
}
