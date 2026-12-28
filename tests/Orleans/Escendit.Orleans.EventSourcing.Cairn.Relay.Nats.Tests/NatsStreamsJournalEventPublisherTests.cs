// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using CloudNative.CloudEvents;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fixtures;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Escendit.Orleans.Streaming.Nats.Configuration;
using global::Orleans.Runtime;
using global::Orleans.Streams;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests the NATS publisher: each event as the provider's CloudEvent, on the provider's stream, in order, with the
/// provider's own type prefix, and a batch with an event the provider can never accept published not at all
/// (ADR 0012).
/// </summary>
public class NatsStreamsJournalEventPublisherTests
{
    private const string ProviderName = "nats";

    private readonly RecordingStreamProvider _streams = new(ProviderName);

    /// <summary>
    /// Each event is published, in order, as its CloudEvent, on the stream of its event type and aggregate.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchWhenPublishingThenPublishesEachEventAsItsCloudEventOnItsStream()
    {
        var placed = RelayedEventFixture.Valid();
        var lineAdded = placed with
        {
            Id = Guid.Parse("0194a3b2-6c00-7000-8000-0000000000a2"),
            Type = "com.example.sales.order.line-added.v1",
            AggregateVersion = 2,
        };
        using var services = CreateServices("com.example.");
        var publisher = new NatsStreamsJournalEventPublisher(services, ProviderName);

        await publisher.PublishAsync("sales.order", [placed, lineAdded], TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                (StreamId.Create("sales.order.placed.v1", "org-01/order-12345"), placed.Id.ToString()),
                (StreamId.Create("sales.order.line-added.v1", "org-01/order-12345"), lineAdded.Id.ToString()),
            ],
            _streams.Published.Select(published => (published.Stream, Assert.IsType<CloudEvent>(published.Item).Id)));
    }

    /// <summary>
    /// The events are published on streams of CloudEvents, which is how the provider's consumers request them: Orleans
    /// binds a stream to one item type in a process, so a relay beside a grain or a client that uses the stream would
    /// otherwise fail every publish.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStreamUsedAsCloudEventsInTheHostWhenPublishingThenPublishesOnIt()
    {
        var relayedEvent = RelayedEventFixture.Valid();
        var streams = new SingleTypeStreamProvider(_streams);
        _ = streams.GetStream<CloudEvent>(StreamId.Create("sales.order.placed.v1", "org-01/order-12345"));
        var services = new ServiceCollection().AddKeyedSingleton<IStreamProvider>(ProviderName, streams);
        services.AddOptions<NatsStreamOptions>(ProviderName).Configure(options => options.TypePrefix = "com.example.");
        using var provider = services.BuildServiceProvider();
        var publisher = new NatsStreamsJournalEventPublisher(provider, ProviderName);

        await publisher.PublishAsync("sales.order", [relayedEvent], TestContext.Current.CancellationToken);

        Assert.Equal(relayedEvent.Id.ToString(), Assert.IsType<CloudEvent>(Assert.Single(_streams.Published).Item).Id);
    }

    /// <summary>
    /// The type prefix is the provider's own, from its options named after it, so the two can't disagree.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenProvidersTypePrefixWhenPublishingThenItsStreamsLeaveThatPrefixOut()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Type = "org.example.eu.sales.order.placed.v1" };
        using var services = CreateServices("org.example.eu.");
        var publisher = new NatsStreamsJournalEventPublisher(services, ProviderName);

        await publisher.PublishAsync("sales.order", [relayedEvent], TestContext.Current.CancellationToken);

        Assert.Equal("org.example.eu.", publisher.TypePrefix);
        Assert.Equal(StreamId.Create("sales.order.placed.v1", "org-01/order-12345"), Assert.Single(_streams.Published).Stream);
    }

    /// <summary>
    /// A batch with an event the provider can never accept, anywhere in it, isn't published at all: the publisher
    /// throws what's wrong with it, so the relay retries the batch and its partition stops with that reason.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchWithEventTheProviderRejectsWhenPublishingThenPublishesNothingAndThrows()
    {
        var valid = RelayedEventFixture.Valid();
        var rejected = valid with { Id = Guid.Parse("0194a3b2-6c00-7000-8000-0000000000a3"), Subject = "order.12345" };
        using var services = CreateServices("com.example.");
        var publisher = new NatsStreamsJournalEventPublisher(services, ProviderName);

        var exception = await Assert.ThrowsAsync<RelayedEventNotPublishableException>(() =>
            publisher.PublishAsync("sales.order", [valid, valid with { AggregateVersion = 2 }, rejected], TestContext.Current.CancellationToken));

        Assert.Equal((rejected.Id, "subject"), (exception.EventId, exception.AttributeName));
        Assert.Empty(_streams.Published);
    }

    /// <summary>
    /// A publish that fails stops the batch there, and throws, so the relay publishes the whole batch again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenFailingStreamWhenPublishingThenStopsAtTheFailureAndThrows()
    {
        _streams.FailAt = 2;
        var valid = RelayedEventFixture.Valid();
        using var services = CreateServices("com.example.");
        var publisher = new NatsStreamsJournalEventPublisher(services, ProviderName);

        await Assert.ThrowsAsync<InvalidOperationException>(() => publisher.PublishAsync(
            "sales.order",
            [valid, valid with { AggregateVersion = 2 }, valid with { AggregateVersion = 3 }],
            TestContext.Current.CancellationToken));

        Assert.Single(_streams.Published);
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
        using var services = CreateServices("com.example.");

        Assert.Throws<ArgumentException>(() => new NatsStreamsJournalEventPublisher(services, name));
    }

    private ServiceProvider CreateServices(string typePrefix)
    {
        var services = new ServiceCollection().AddKeyedSingleton<IStreamProvider>(ProviderName, _streams);
        services.AddOptions<NatsStreamOptions>(ProviderName).Configure(options => options.TypePrefix = typePrefix);
        return services.BuildServiceProvider();
    }
}
