// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Streams;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using global::Orleans.Runtime;
using global::Orleans.Streams;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests the Orleans Streams publisher: one stream per aggregate by default, the events in order, a stop at the first
/// that fails, the two seams, the stream id and the stream item, and streams of the item's type (ADR 0007, #68).
/// </summary>
public class OrleansStreamJournalEventPublisherTests
{
    private const string ProviderName = "relay-streams";

    private readonly RecordingStreamProvider _streams = new(ProviderName);

    /// <summary>
    /// By default, each event is published as itself, in order, on the stream of its aggregate: the aggregate type,
    /// with the key <c>&lt;organization&gt;/&lt;aggregate id&gt;</c>.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDefaultOptionsWhenPublishingThenPublishesEachEventOnItsAggregatesStream()
    {
        var events = new[] { TestEvents.Create(1), TestEvents.Create(2) with { Subject = "order-02" } };
        using var services = CreateServices();
        var publisher = new OrleansStreamJournalEventPublisher(services, Options(_ => { }));

        await publisher.PublishAsync("sales.order", events, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                (StreamId.Create("sales.order", "org-01/order-01"), (object)events[0]),
                (StreamId.Create("sales.order", "org-01/order-02"), (object)events[1]),
            ],
            _streams.Published);
    }

    /// <summary>
    /// A publish that fails stops the batch there, and throws, so the relay publishes the whole batch again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailingStreamWhenPublishingThenStopsAtTheFailureAndThrows()
    {
        _streams.FailAt = 2;
        using var services = CreateServices();
        var publisher = new OrleansStreamJournalEventPublisher(services, Options(_ => { }));

        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(
            "sales.order",
            [TestEvents.Create(1), TestEvents.Create(2), TestEvents.Create(3)],
            TestContext.Current.CancellationToken));

        Assert.Equal([1], _streams.Published.Select(published => ((RelayedEvent)published.Item).AggregateVersion));
    }

    /// <summary>
    /// By default, the events are published on streams of <see cref="RelayedEvent"/>, the type a consumer subscribes
    /// with: Orleans binds a stream to one item type in a process, so a relay beside a grain or a client that uses the
    /// stream would otherwise fail every publish.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStreamUsedAsRelayedEventsInTheHostWhenPublishingThenPublishesOnIt()
    {
        var streams = new SingleTypeStreamProvider(_streams);
        _ = streams.GetStream<RelayedEvent>(StreamId.Create("sales.order", "org-01/order-01"));
        using var services = CreateServices(streams);
        var publisher = new OrleansStreamJournalEventPublisher(services, Options(_ => { }));

        await publisher.PublishAsync("sales.order", [TestEvents.Create(1)], TestContext.Current.CancellationToken);

        Assert.Equal(1, Assert.IsType<RelayedEvent>(Assert.Single(_streams.Published).Item).AggregateVersion);
    }

    /// <summary>
    /// A stream provider with its own conventions gets its own stream id, and its own item type, on streams of that
    /// type.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMappersWhenPublishingThenUsesTheirStreamAndItemOnStreamsOfTheItemsType()
    {
        var streams = new SingleTypeStreamProvider(_streams);
        _ = streams.GetStream<string>(StreamId.Create("com.example.sales.order.placed.v1", "org-01"));
        using var services = CreateServices(streams);
        var publisher = new OrleansStreamJournalEventPublisher<string>(
            services,
            Options(options =>
                options.StreamIdMapper = relayedEvent => StreamId.Create(relayedEvent.Type, relayedEvent.Organization)),
            relayedEvent => relayedEvent.Id.ToString());

        await publisher.PublishAsync("sales.order", [TestEvents.Create(1)], TestContext.Current.CancellationToken);

        var published = Assert.Single(_streams.Published);
        Assert.Equal(StreamId.Create("com.example.sales.order.placed.v1", "org-01"), published.Stream);
        Assert.Equal(new Guid(1, 0, 0, new byte[8]).ToString(), published.Item);
    }

    /// <summary>
    /// Without an item mapper, the publisher of another item type isn't created.
    /// </summary>
    [Fact]
    public void GivenNoItemMapperWhenCreatingThePublisherThenThrows()
    {
        using var services = CreateServices();

        Assert.Throws<ArgumentNullException>(
            "itemMapper",
            () => new OrleansStreamJournalEventPublisher<string>(services, Options(_ => { }), null!));
    }

    /// <summary>
    /// Without a stream provider's name, the publisher isn't created.
    /// </summary>
    /// <param name="name">The name.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenNoStreamProviderNameWhenCreatingThePublisherThenThrows(string name)
    {
        using var services = CreateServices();

        var exception = Assert.Throws<ArgumentException>(() =>
            new OrleansStreamJournalEventPublisher(services, Options(options => options.StreamProviderName = name)));

        Assert.Contains(nameof(OrleansStreamPublisherOptions.StreamProviderName), exception.Message, StringComparison.Ordinal);
    }

    private static IOptions<OrleansStreamPublisherOptions> Options(Action<OrleansStreamPublisherOptions> configure)
    {
        var options = new OrleansStreamPublisherOptions { StreamProviderName = ProviderName };
        configure(options);
        return Microsoft.Extensions.Options.Options.Create(options);
    }

    private ServiceProvider CreateServices(IStreamProvider? streams = null) =>
        new ServiceCollection().AddKeyedSingleton<IStreamProvider>(ProviderName, streams ?? _streams).BuildServiceProvider();
}
