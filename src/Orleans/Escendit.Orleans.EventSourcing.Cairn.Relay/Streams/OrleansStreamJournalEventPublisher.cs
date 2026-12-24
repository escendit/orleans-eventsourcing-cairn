// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;

using global::Orleans.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Publishes relayed events to an Orleans stream provider, one stream per aggregate by default (see
/// <see cref="OrleansStreamPublisherOptions"/>), so the stream provider chooses the broker.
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
    private readonly IServiceProvider _services;
    private readonly OrleansStreamPublisherOptions _options;
    private IStreamProvider? _streamProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrleansStreamJournalEventPublisher"/> class.
    /// </summary>
    /// <param name="services">The services the stream provider is registered in.</param>
    /// <param name="options">The publisher's options.</param>
    /// <exception cref="ArgumentException">The options name no stream provider.</exception>
    public OrleansStreamJournalEventPublisher(IServiceProvider services, IOptions<OrleansStreamPublisherOptions> options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        _services = services;
        _options = options.Value;
        if (string.IsNullOrWhiteSpace(_options.StreamProviderName))
        {
            throw new ArgumentException(
                $"{nameof(OrleansStreamPublisherOptions.StreamProviderName)} must name the Orleans stream provider "
                + "to publish to.",
                nameof(options));
        }

        if (_options.StreamIdMapper is null)
        {
            throw new ArgumentNullException(
                nameof(options),
                $"{nameof(OrleansStreamPublisherOptions.StreamIdMapper)} must not be null.");
        }

        if (_options.ItemMapper is null)
        {
            throw new ArgumentNullException(
                nameof(options),
                $"{nameof(OrleansStreamPublisherOptions.ItemMapper)} must not be null.");
        }
    }

    /// <inheritdoc />
    public async Task PublishAsync(
        string aggregateType,
        IReadOnlyList<RelayedEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        _streamProvider ??= _services.GetRequiredKeyedService<IStreamProvider>(_options.StreamProviderName);
        foreach (var relayedEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stream = _streamProvider.GetStream<object>(_options.StreamIdMapper(relayedEvent));
            await stream.OnNextAsync(_options.ItemMapper(relayedEvent));
        }
    }
}
