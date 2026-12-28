// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;

using global::Orleans.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Publishes relayed events to an Orleans stream provider as items of their own type, on streams of that type, for a
/// stream provider with its own conventions, such as one that only accepts a CloudEvents SDK type.
/// <see cref="OrleansStreamJournalEventPublisher"/> publishes the <see cref="RelayedEvent"/> itself.
/// </summary>
/// <typeparam name="TItem">
/// The stream item: the type the stream's consumers subscribe with. Orleans binds a stream to one item type in a
/// process, so a relay that published another type beside a grain or a client that uses the stream would fail every
/// publish.
/// </typeparam>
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
public sealed class OrleansStreamJournalEventPublisher<TItem> : IJournalEventPublisher
    where TItem : notnull
{
    private readonly IServiceProvider _services;
    private readonly OrleansStreamPublisherOptions _options;
    private readonly Func<RelayedEvent, TItem> _itemMapper;
    private IStreamProvider? _streamProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="OrleansStreamJournalEventPublisher{TItem}"/> class.
    /// </summary>
    /// <param name="services">The services the stream provider is registered in.</param>
    /// <param name="options">The publisher's options.</param>
    /// <param name="itemMapper">Maps an event to the item it's published as.</param>
    /// <exception cref="ArgumentException">The options name no stream provider.</exception>
    public OrleansStreamJournalEventPublisher(
        IServiceProvider services,
        IOptions<OrleansStreamPublisherOptions> options,
        Func<RelayedEvent, TItem> itemMapper)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(itemMapper);
        _services = services;
        _options = options.Value;
        _itemMapper = itemMapper;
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
            var stream = _streamProvider.GetStream<TItem>(_options.StreamIdMapper(relayedEvent));
            await stream.OnNextAsync(_itemMapper(relayedEvent));
        }
    }
}
