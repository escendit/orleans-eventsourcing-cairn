// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

/// <summary>
/// Publishes relayed events to a broker. The relay calls it with each batch it reads, in order, and acknowledges the
/// batch only after it completes.
/// </summary>
/// <remarks>
/// A publish that throws is retried, the whole batch, with backoff, and the relay's position doesn't move: an event
/// that can never be published stops its partition. So a publisher may be called again with events it already
/// published, and a consumer deduplicates on <see cref="RelayedEvent.Id"/>. An application that wants a dead-letter
/// queue builds it into its publisher.
/// </remarks>
public interface IJournalEventPublisher
{
    /// <summary>
    /// Publishes events of one aggregate type, in order.
    /// </summary>
    /// <param name="aggregateType">The aggregate type of every event, such as <c>sales.order</c>.</param>
    /// <param name="events">The events, in the relay's order: each stream's in version order. Never empty.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once the broker has every event, or fails.</returns>
    Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken);
}
