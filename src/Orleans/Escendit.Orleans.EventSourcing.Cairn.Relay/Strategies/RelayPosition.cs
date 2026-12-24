// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Where a batch ends in its partition. Only its strategy reads it: the relay only hands it back, in
/// <see cref="IRelayClaim.AcknowledgeAsync"/>.
/// </summary>
public abstract class RelayPosition
{
}
