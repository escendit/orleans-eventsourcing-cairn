// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Streams;
using global::Orleans.Hosting;
using global::Orleans.Runtime;
using global::Orleans.Streams;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Runs the relay end to end into Orleans: the journal on PostgreSQL, the transaction horizon, the relay loop, and
/// the default Orleans Streams publisher on a real cluster's memory streams, read by a stream subscriber. The relay
/// runs in a host of its own, publishing through a cluster client, or in the silo.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class OrleansStreamRelayTests(PostgreSqlContainerFixture postgres)
{
    private const string Relay = "orders-to-streams";

    private const string StreamProvider = "relay";

    /// <summary>
    /// Every appended event reaches its aggregate's Orleans stream, in version order, as stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendedEventsWhenRelayingToOrleansStreamsThenTheSubscriberGetsThemInOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_orleans_streams", cancellationToken);
        await using var cluster = await StartClusterAsync(configure: null, cancellationToken);
        var subscriber = await Subscriber.SubscribeAsync(cluster, "sales.order", "org-01/order-01", 3);
        for (var version = 1; version <= 3; version++)
        {
            await journal.AppendAsync("sales.order", "order-01", version, version, cancellationToken);
        }

        await RelayUntilAsync(journal, cluster, subscriber.All, cancellationToken);
        var received = await subscriber.UnsubscribeAsync();

        Assert.Equal([1, 2, 3], received.Select(relayedEvent => relayedEvent.AggregateVersion));
        Assert.Equal(
            [RelayJournal.EventId(1), RelayJournal.EventId(2), RelayJournal.EventId(3)],
            received.Select(relayedEvent => relayedEvent.Id));
        Assert.All(received, relayedEvent =>
        {
            Assert.Equal("sales.order", relayedEvent.AggregateType);
            Assert.Equal("org-01", relayedEvent.Organization);
            Assert.Equal("order-01", relayedEvent.Subject);
        });
    }

    /// <summary>
    /// A relay hosted in the silo, with the publisher registered as the README shows, publishes from outside any grain
    /// to the silo's own stream provider, and every event reaches its stream in version order.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelayHostedInTheSiloWhenRelayingThenTheSubscriberGetsEveryEventInOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_orleans_silo", cancellationToken);

        // The strategy polls on the journal's manual clock, which the pump moves on; the loop's first claim cycle,
        // which runs at once, claims the partition.
        await using var pump = new ClockPump(journal.Time, cancellationToken);
        await using var cluster = await StartClusterAsync(
            silo => silo.Services
                .Configure<OrleansStreamPublisherOptions>(options => options.StreamProviderName = StreamProvider)
                .AddCairnRelay(Relay, relay => relay
                    .WithPublisher<OrleansStreamJournalEventPublisher>()
                    .UseStrategy(_ => journal.CreateStrategy(Relay))),
            cancellationToken);
        var subscriber = await Subscriber.SubscribeAsync(cluster, "sales.order", "org-01/order-01", 3);

        // Appended once subscribed: memory streams deliver only to the subscribers they have.
        for (var version = 1; version <= 3; version++)
        {
            await journal.AppendAsync("sales.order", "order-01", version, version, cancellationToken);
        }

        await subscriber.All.WaitAsync(cancellationToken);
        var received = await subscriber.UnsubscribeAsync();

        Assert.Equal([1, 2, 3], received.Select(relayedEvent => relayedEvent.AggregateVersion));
        Assert.Equal(
            [RelayJournal.EventId(1), RelayJournal.EventId(2), RelayJournal.EventId(3)],
            received.Select(relayedEvent => relayedEvent.Id));
    }

    private static async Task<InProcessTestCluster> StartClusterAsync(
        Action<ISiloBuilder>? configure,
        CancellationToken cancellationToken)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddMemoryStreams(StreamProvider).AddMemoryGrainStorage("PubSubStore");
            configure?.Invoke(silo);
        });
        builder.ConfigureClient(client => client.AddMemoryStreams(StreamProvider));
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return cluster;
    }

    // Runs the relay, publishing through the cluster's client, until a task completes.
    private static async Task RelayUntilAsync(
        RelayJournal journal,
        InProcessTestCluster cluster,
        Task until,
        CancellationToken cancellationToken)
    {
        await using var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(journal.Time)
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => new OrleansStreamJournalEventPublisher(
                    cluster.Client.ServiceProvider,
                    Options.Create(new OrleansStreamPublisherOptions { StreamProviderName = StreamProvider })))
                .UseStrategy(_ => journal.CreateStrategy(Relay)))
            .BuildServiceProvider();
        var service = services.GetServices<IHostedService>().Single();
        await using var pump = new ClockPump(journal.Time, cancellationToken);
        await service.StartAsync(cancellationToken);
        try
        {
            await until.WaitAsync(cancellationToken);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    // A client-side subscriber to one stream, as a stream of RelayedEvent, the type the publisher publishes on, which
    // completes All once it has received a number of events.
    private sealed class Subscriber
    {
        private readonly List<RelayedEvent> _received = [];
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly int _expected;
        private StreamSubscriptionHandle<RelayedEvent>? _handle;

        private Subscriber(int expected) => _expected = expected;

        public Task All => _all.Task;

        public static async Task<Subscriber> SubscribeAsync(
            InProcessTestCluster cluster,
            string streamNamespace,
            string key,
            int expected)
        {
            var subscriber = new Subscriber(expected);
            var stream = cluster.Client.GetStreamProvider(StreamProvider)
                .GetStream<RelayedEvent>(StreamId.Create(streamNamespace, key));
            subscriber._handle = await stream.SubscribeAsync((item, _) => subscriber.OnNext(item));
            return subscriber;
        }

        public async Task<IReadOnlyList<RelayedEvent>> UnsubscribeAsync()
        {
            if (_handle is not null)
            {
                await _handle.UnsubscribeAsync();
            }

            lock (_received)
            {
                return [.. _received];
            }
        }

        private Task OnNext(RelayedEvent item)
        {
            lock (_received)
            {
                _received.Add(item);
                if (_received.Count == _expected)
                {
                    _all.TrySetResult();
                }
            }

            return Task.CompletedTask;
        }
    }
}
