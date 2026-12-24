// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;

using global::Orleans.Runtime;

/// <summary>
/// Options for <see cref="OrleansStreamJournalEventPublisher"/>: the stream provider it publishes to, and how it maps
/// a relayed event to a stream and to a stream item.
/// </summary>
public sealed class OrleansStreamPublisherOptions
{
    /// <summary>
    /// Gets or sets the name of the Orleans stream provider to publish to, registered in the relay's host.
    /// </summary>
    /// <value>The name. Required.</value>
    public string StreamProviderName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the stream an event is published on. The default,
    /// <see cref="DefaultStreamId"/>, gives each aggregate its own stream.
    /// </summary>
    /// <value>The mapping.</value>
    public Func<RelayedEvent, StreamId> StreamIdMapper { get; set; } = DefaultStreamId;

    /// <summary>
    /// Gets or sets the item an event is published as, for a stream provider with its own conventions, such as one
    /// that only accepts a CloudEvents SDK type. The default publishes the <see cref="RelayedEvent"/> itself.
    /// </summary>
    /// <value>The mapping.</value>
    public Func<RelayedEvent, object> ItemMapper { get; set; } = DefaultItem;

    /// <summary>
    /// Returns the stream of an event's aggregate: the namespace is its aggregate type, and the key
    /// <c>&lt;organization&gt;/&lt;aggregate id&gt;</c>, so each aggregate's events go to one stream, in order.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <returns>The stream id, such as <c>sales.order/org-01/order-01</c>.</returns>
    public static StreamId DefaultStreamId(RelayedEvent relayedEvent)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        return StreamId.Create(relayedEvent.AggregateType, $"{relayedEvent.Organization}/{relayedEvent.Subject}");
    }

    /// <summary>
    /// Returns the event itself, as the stream item.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <returns>The same event.</returns>
    public static object DefaultItem(RelayedEvent relayedEvent)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        return relayedEvent;
    }
}
