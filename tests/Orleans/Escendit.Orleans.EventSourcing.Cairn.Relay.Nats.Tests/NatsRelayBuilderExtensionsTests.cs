// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using Escendit.Orleans.Streaming.Nats.Configuration;
using global::Orleans.Streams;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests <c>WithNatsStreamsPublisher</c>, which makes the NATS publisher a relay's publisher.
/// </summary>
public class NatsRelayBuilderExtensionsTests
{
    private const string Relay = "orders-to-nats";

    /// <summary>
    /// The relay publishes through the NATS stream provider registered under the name, with its type prefix.
    /// </summary>
    [Fact]
    public void GivenStreamProviderNameWhenAddingTheNatsPublisherThenTheRelayPublishesThroughIt()
    {
        var services = new ServiceCollection().AddKeyedSingleton<IStreamProvider>("nats", new RecordingStreamProvider("nats"));
        services.AddOptions<NatsStreamOptions>("nats").Configure(options => options.TypePrefix = "com.example.");

        services.AddCairnRelay(Relay, relay => relay
            .WithNatsStreamsPublisher("nats")
            .UseStrategy(_ => new FakeRelayStrategy(new RelayLog())));

        using var provider = services.BuildServiceProvider();
        var publisher = Assert.IsType<NatsStreamsJournalEventPublisher>(
            provider.GetRequiredKeyedService<IJournalEventPublisher>(Relay));
        Assert.Equal(("nats", "com.example."), (publisher.StreamProviderName, publisher.TypePrefix));
    }

    /// <summary>
    /// Without a stream provider's name, the relay isn't added.
    /// </summary>
    /// <param name="name">The name.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenNoStreamProviderNameWhenAddingTheNatsPublisherThenThrows(string name)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() => services.AddCairnRelay(Relay, relay => relay
            .WithNatsStreamsPublisher(name)
            .UseStrategy(_ => new FakeRelayStrategy(new RelayLog()))));
    }
}
