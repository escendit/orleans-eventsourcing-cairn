// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Events a claim read, in the strategy's order, and the position after the last of them.
/// </summary>
/// <param name="Events">The events. Never empty.</param>
/// <param name="Position">Where the batch ends, which the relay acknowledges once the batch is published.</param>
public sealed record RelayBatch(IReadOnlyList<RelayedEvent> Events, RelayPosition Position)
{
    /// <summary>
    /// Gets a value indicating whether the strategy knew, as it read the batch, that more committed events follow it
    /// in the partition (ADR 0010). While they do, the relay's health check keeps reporting the partition's lag
    /// between two batches.
    /// </summary>
    /// <value>
    /// <see langword="true"/> only when the strategy knows more follows; <see langword="false"/>, the default, when
    /// the batch reaches the end of what it can read, or when it can't tell.
    /// </value>
    public bool HasMore { get; init; }
}
