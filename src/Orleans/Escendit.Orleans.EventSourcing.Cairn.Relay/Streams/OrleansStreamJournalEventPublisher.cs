// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;

using Microsoft.Extensions.Options;

/// <summary>
/// Publishes relayed events to an Orleans stream provider, one stream per aggregate by default (see
/// <see cref="OrleansStreamPublisherOptions"/>), so the stream provider chooses the broker. Each event is published as
/// itself, on streams of <see cref="RelayedEvent"/>, so a consumer subscribes with
/// <c>GetStream&lt;RelayedEvent&gt;</c>. <see cref="OrleansStreamJournalEventPublisher{TItem}"/> publishes another
/// item type.
/// </summary>
/// <remarks>
/// <para>
/// It publishes a batch's events one at a time, in order, and stops at the first that fails, so the relay publishes
/// the whole batch again. Its delivery is the stream provider's: a persistent provider has an event once
/// <c>OnNextAsync</c> completes, while memory streams lose what's in flight when a silo stops.
/// </para>
/// <para>
/// It needs the stream provider registered in the relay's host, by a cluster client or a silo, under
/// <see cref="OrleansStreamPublisherOptions.StreamProviderName"/>. It finds it at the first publish.
/// </para>
/// </remarks>
public sealed class OrleansStreamJournalEventPublisher : IJournalEventPublisher
{
    private readonly OrleansStreamJournalEventPublisher<RelayedEvent> _publisher;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrleansStreamJournalEventPublisher"/> class.
    /// </summary>
    /// <param name="services">The services the stream provider is registered in.</param>
    /// <param name="options">The publisher's options.</param>
    /// <exception cref="ArgumentException">The options name no stream provider.</exception>
    public OrleansStreamJournalEventPublisher(IServiceProvider services, IOptions<OrleansStreamPublisherOptions> options) =>
        _publisher = new OrleansStreamJournalEventPublisher<RelayedEvent>(services, options, Self);

    /// <inheritdoc />
    public Task PublishAsync(
        string aggregateType,
        IReadOnlyList<RelayedEvent> events,
        CancellationToken cancellationToken) =>
        _publisher.PublishAsync(aggregateType, events, cancellationToken);

    private static RelayedEvent Self(RelayedEvent relayedEvent) => relayedEvent;
}
