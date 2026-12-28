// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;
using Escendit.Orleans.Streaming.Nats.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Publishes relayed events to NATS JetStream, through the <c>Escendit.Orleans.Streaming.Nats</c> stream provider:
/// each event as the provider's CloudEvent, as stored and never upcast, on the provider's stream of its event type and
/// aggregate (see <see cref="RelayedEventCloudEvents"/> and ADR 0012).
/// </summary>
/// <remarks>
/// <para>
/// It's an <see cref="OrleansStreamJournalEventPublisher"/> with the provider's stream id and stream item, which
/// first checks every event of a batch against the provider's rules. An event the provider can never accept, such as
/// an aggregate id with a <c>.</c> or an event without a <c>dataschema</c>, throws
/// <see cref="RelayedEventNotPublishableException"/>, and nothing of the batch is published: the relay retries it, and
/// its partition stops until the event can be published.
/// </para>
/// <para>
/// The type prefix is the provider's own <see cref="NatsStreamOptions.TypePrefix"/>, read from its options, which are
/// named after it, when the publisher is created. The provider, with its NATS connection, must be registered in the
/// relay's host under the name, by a cluster client or a silo (<c>AddNatsStreams</c>). JetStream has an event once its
/// publish completes, and drops one published again within the stream's <c>DuplicateWindow</c>, by its <c>id</c>.
/// </para>
/// </remarks>
public sealed class NatsStreamsJournalEventPublisher : IJournalEventPublisher
{
    private readonly OrleansStreamJournalEventPublisher _streams;

    /// <summary>
    /// Initializes a new instance of the <see cref="NatsStreamsJournalEventPublisher"/> class.
    /// </summary>
    /// <param name="services">The services the stream provider and its options are registered in.</param>
    /// <param name="streamProviderName">The name of the NATS stream provider, such as <c>nats</c>.</param>
    /// <exception cref="ArgumentException"><paramref name="streamProviderName"/> is empty or white space.</exception>
    public NatsStreamsJournalEventPublisher(IServiceProvider services, string streamProviderName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamProviderName);

        var typePrefix = services.GetRequiredService<IOptionsMonitor<NatsStreamOptions>>().Get(streamProviderName).TypePrefix;
        StreamProviderName = streamProviderName;
        TypePrefix = typePrefix;
        _streams = new OrleansStreamJournalEventPublisher(
            services,
            Options.Create(new OrleansStreamPublisherOptions
            {
                StreamProviderName = streamProviderName,
                StreamIdMapper = relayedEvent => RelayedEventCloudEvents.MapStreamId(relayedEvent, typePrefix),
                ItemMapper = relayedEvent => RelayedEventCloudEvents.MapCloudEvent(relayedEvent, typePrefix),
            }));
    }

    /// <summary>
    /// Gets the name of the NATS stream provider the events are published through.
    /// </summary>
    /// <value>The name, such as <c>nats</c>.</value>
    public string StreamProviderName { get; }

    /// <summary>
    /// Gets the provider's type prefix: the part of every event's <c>type</c> that isn't in its stream.
    /// </summary>
    /// <value>The prefix, such as <c>com.example.</c>.</value>
    public string TypePrefix { get; }

    /// <inheritdoc />
    /// <exception cref="RelayedEventNotPublishableException">
    /// An event of the batch can never be published to the provider. Nothing of the batch is published.
    /// </exception>
    public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        foreach (var relayedEvent in events)
        {
            RelayedEventNatsCheck.ThrowIfNotPublishable(relayedEvent, TypePrefix);
        }

        return _streams.PublishAsync(aggregateType, events, cancellationToken);
    }
}
