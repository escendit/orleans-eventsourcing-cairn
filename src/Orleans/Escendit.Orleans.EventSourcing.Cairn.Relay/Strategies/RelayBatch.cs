// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Events a claim read, in the strategy's order, and the position after the last of them.
/// </summary>
/// <param name="Events">The events. Never empty.</param>
/// <param name="Position">Where the batch ends, which the relay acknowledges once the batch is published.</param>
public sealed record RelayBatch(IReadOnlyList<RelayedEvent> Events, RelayPosition Position);
