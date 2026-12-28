// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;

/// <summary>
/// Publishes a relay's events to NATS JetStream: <c>relay.WithNatsStreamsPublisher("nats")</c>.
/// </summary>
public static class NatsRelayBuilderExtensions
{
    /// <summary>
    /// Makes the relay publish its events to NATS JetStream, through the <c>Escendit.Orleans.Streaming.Nats</c> stream
    /// provider registered under <paramref name="streamProviderName"/> (see <see cref="NatsStreamsJournalEventPublisher"/>).
    /// </summary>
    /// <remarks>
    /// Register the provider in the relay's host yourself, by a cluster client or a silo, with its NATS connection,
    /// such as <c>client.AddNatsStreams("nats", options => options.TypePrefix = "com.example.")</c>. The type prefix
    /// is read from it, and must be the prefix of every event type the relay publishes.
    /// </remarks>
    /// <param name="relay">The relay.</param>
    /// <param name="streamProviderName">The name of the NATS stream provider, such as <c>nats</c>.</param>
    /// <returns>The same relay builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="streamProviderName"/> is empty or white space.</exception>
    /// <exception cref="InvalidOperationException">The relay has a publisher already.</exception>
    public static JournalRelayBuilder WithNatsStreamsPublisher(this JournalRelayBuilder relay, string streamProviderName)
    {
        ArgumentNullException.ThrowIfNull(relay);
        ArgumentException.ThrowIfNullOrWhiteSpace(streamProviderName);

        return relay.WithPublisher(services => new NatsStreamsJournalEventPublisher(services, streamProviderName));
    }
}
