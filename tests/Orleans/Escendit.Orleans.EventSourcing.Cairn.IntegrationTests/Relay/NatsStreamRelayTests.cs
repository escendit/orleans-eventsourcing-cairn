// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using CloudNative.CloudEvents;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Escendit.Orleans.Streaming.Nats.Configuration;
using global::Orleans.Hosting;
using global::Orleans.Runtime;
using global::Orleans.Streams;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NATS.Client.Core;
using NATS.Client.JetStream;
using Xunit;

/// <summary>
/// Runs the relay end to end into NATS JetStream (ADR 0012): the journal on PostgreSQL, the transaction horizon, the
/// relay loop, and the NATS publisher through the <c>Escendit.Orleans.Streaming.Nats</c> stream provider of a real
/// cluster, read back from JetStream and by an Orleans subscriber.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
/// <param name="nats">The NATS server.</param>
public class NatsStreamRelayTests(PostgreSqlContainerFixture postgres, NatsContainerFixture nats)
    : IClassFixture<NatsContainerFixture>
{
    private const string Relay = "orders-to-nats";

    private const string StreamProvider = "nats";

    private const string TypePrefix = "com.example.";

    /// <summary>
    /// Every appended event arrives in JetStream once, in the relay's order, as the provider's CloudEvent: its id as
    /// <c>Nats-Msg-Id</c>, its stored bytes as the body, and its attributes as headers. An Orleans subscriber to the
    /// stream of its event type and aggregate, in the host the relay publishes from, receives its events in version
    /// order.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendedEventsWhenRelayingToNatsThenEachArrivesOnceInVersionOrderAsStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var names = new NatsNames("ordered");
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_nats_ordered", cancellationToken);
        await using var connection = nats.CreateConnection();
        await using var cluster = await StartClusterAsync(connection, names, cancellationToken);
        var subscriber = await Subscriber.SubscribeAsync(
            cluster,
            StreamId.Create("sales.order.placed.v1", "org-01/order-01"),
            expected: 3);
        for (var version = 1; version <= 3; version++)
        {
            await journal.AppendAsync("sales.order", "order-01", version, version, cancellationToken);
        }

        await journal.AppendAsync("sales.order", "order-02", 1, 4, cancellationToken);

        var publisher = new ObservingPublisher(new NatsStreamsJournalEventPublisher(cluster.Client.ServiceProvider, StreamProvider));
        var messages = await RelayAndReadAsync(journal, publisher, connection, names, count: 4, cancellationToken);
        await subscriber.All.WaitAsync(cancellationToken);
        var received = await subscriber.UnsubscribeAsync();

        Assert.Equal(
            [RelayJournal.EventId(1), RelayJournal.EventId(2), RelayJournal.EventId(3), RelayJournal.EventId(4)],
            messages.Select(message => Guid.Parse(Header(message, "Nats-Msg-Id"))));
        Assert.All(messages.Zip([1, 2, 3, 4], [("order-01", 1), ("order-01", 2), ("order-01", 3), ("order-02", 1)]), pair =>
        {
            var (message, number, (aggregateId, version)) = (pair.First, pair.Second, pair.Third);
            var stored = RelayJournal.CreateEvent(number);
            Assert.EndsWith($".org-01.sales.order.placed.v1.{aggregateId}", message.Subject, StringComparison.Ordinal);
            Assert.StartsWith($"{names.SubjectPrefix}.", message.Subject, StringComparison.Ordinal);
            Assert.Equal(stored.Data!.Value.ToArray(), message.Data);
            Assert.Equal(stored.Id.ToString(), Header(message, "ce-id"));
            Assert.Equal(stored.Type, Header(message, "ce-type"));
            Assert.Equal(aggregateId, Header(message, "ce-subject"));
            Assert.Equal("org-01", Header(message, "ce-organization"));
            Assert.Equal("sales.order", Header(message, "ce-aggregatetype"));
            Assert.Equal(version.ToString(CultureInfo.InvariantCulture), Header(message, "ce-aggregateversion"));
            Assert.Equal(stored.PartitionKey, Header(message, "ce-partitionkey"));
            Assert.Equal(stored.RaisedAt, DateTimeOffset.Parse(Header(message, "ce-raisedat"), CultureInfo.InvariantCulture));
            Assert.True(DateTimeOffset.TryParse(Header(message, "ce-recordedat"), CultureInfo.InvariantCulture, out _));
        });
        Assert.Equal(
            [RelayJournal.EventId(1), RelayJournal.EventId(2), RelayJournal.EventId(3)],
            received.Select(cloudEvent => Guid.Parse(cloudEvent.Id!)));

        // The provider decodes an extension it doesn't know, such as aggregateversion, as a string.
        Assert.Equal(["1", "2", "3"], received.Select(cloudEvent => cloudEvent["aggregateversion"]));
    }

    /// <summary>
    /// Events published again, as a relay does after it loses a claim, are dropped by JetStream by their id: the
    /// stream holds each event once.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelayedEventsWhenPublishingThemAgainThenJetStreamHoldsEachOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var names = new NatsNames("deduplicated");
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_nats_deduplicated", cancellationToken);
        await using var connection = nats.CreateConnection();
        await using var cluster = await StartClusterAsync(connection, names, cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 1, 1, cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 2, 2, cancellationToken);
        var publisher = new ObservingPublisher(new NatsStreamsJournalEventPublisher(cluster.Client.ServiceProvider, StreamProvider));
        _ = await RelayAndReadAsync(journal, publisher, connection, names, count: 2, cancellationToken);

        foreach (var batch in publisher.Published)
        {
            await publisher.PublishAsync("sales.order", batch, cancellationToken);
        }

        var stream = await new NatsJSContext(connection).GetStreamAsync(names.Stream, cancellationToken: cancellationToken);
        Assert.NotEmpty(publisher.Published);
        Assert.Equal(2, stream.Info.State.Messages);
    }

    /// <summary>
    /// Every committed event fixture is accepted by the provider and stored in JetStream, as stored: the stand-in for
    /// a unit test with the provider's envelope validator, which isn't public (escendit/orleans-streaming-nats#74).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEveryFixtureWhenPublishingToNatsThenTheProviderStoresEachAsStored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var names = new NatsNames("fixtures");
        await using var connection = nats.CreateConnection();
        await using var cluster = await StartClusterAsync(connection, names, cancellationToken);
        var fixtures = EventFixture.LoadAll("sales.order");
        var events = fixtures.Select(ToRelayedEvent).ToList();
        var publisher = new NatsStreamsJournalEventPublisher(cluster.Client.ServiceProvider, StreamProvider);

        await publisher.PublishAsync("sales.order", events, cancellationToken);

        var messages = await ReadAsync(connection, names, events.Count, cancellationToken);
        Assert.Equal(events.Select(relayedEvent => relayedEvent.Id), messages.Select(message => Guid.Parse(Header(message, "Nats-Msg-Id"))));
        Assert.Equal(events.Select(relayedEvent => relayedEvent.Data!.Value.ToArray()), messages.Select(message => message.Data));
        Assert.Equal(events.Select(relayedEvent => relayedEvent.DataSchema), messages.Select(message => Header(message, "ce-dataschema")));
    }

    /// <summary>
    /// An event the provider can never accept, such as one whose aggregate id holds a <c>.</c>, stops its partition
    /// with the reason, and publishes nothing of it, while the relay's other partitions go on.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventTheProviderRejectsWhenRelayingToNatsThenItsPartitionStopsAndTheOthersGoOn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var names = new NatsNames("rejected");
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_nats_rejected", cancellationToken);
        await using var connection = nats.CreateConnection();
        await using var cluster = await StartClusterAsync(connection, names, cancellationToken);
        await journal.AppendAsync("sales.order", "order.01", 1, 1, cancellationToken);
        await journal.AppendAsync("sales.invoice", "invoice-01", 1, 2, cancellationToken);
        var publisher = new ObservingPublisher(new NatsStreamsJournalEventPublisher(cluster.Client.ServiceProvider, StreamProvider));

        var messages = await RelayAndReadAsync(
            journal,
            publisher,
            connection,
            names,
            count: 1,
            cancellationToken,
            until: publisher.FirstFailure);

        Assert.Equal(RelayJournal.EventId(2), Guid.Parse(Header(Assert.Single(messages), "Nats-Msg-Id")));
        var failure = Assert.IsType<RelayedEventNotPublishableException>(await publisher.FirstFailure);
        Assert.Equal((RelayJournal.EventId(1), "subject"), (failure.EventId, failure.AttributeName));
        var stream = await new NatsJSContext(connection).GetStreamAsync(names.Stream, cancellationToken: cancellationToken);
        Assert.Equal(1, stream.Info.State.Messages);
    }

    private static RelayedEvent ToRelayedEvent(EventFixture fixture)
    {
        var stored = fixture.Recorded.Event;
        return new RelayedEvent
        {
            Id = stored.Id,
            Source = stored.Source,
            Type = stored.Type,
            Subject = fixture.Stream.AggregateId,
            Time = stored.OccurredAt,
            DataContentType = stored.DataContentType,
            DataSchema = stored.DataSchema,
            Data = stored.Data,
            DataRef = stored.DataRef,
            PartitionKey = stored.PartitionKey,
            CorrelationId = stored.CorrelationId,
            CausationId = stored.CausationId,
            TraceParent = stored.TraceParent,
            TraceState = stored.TraceState,
            AuthType = stored.AuthType,
            AuthId = stored.AuthId,
            RaisedAt = stored.RaisedAt,
            RecordedAt = fixture.Recorded.RecordedAt,
            Organization = fixture.Stream.Organization,
            AggregateType = fixture.Stream.AggregateType,
            AggregateVersion = fixture.Recorded.Version,
        };
    }

    private static string Header(INatsJSMsg<byte[]> message, string name) =>
        message.Headers is { } headers && headers.TryGetValue(name, out var value)
            ? Uri.UnescapeDataString(value.ToString())
            : throw new InvalidOperationException($"The message has no {name} header.");

    private static async Task<InProcessTestCluster> StartClusterAsync(
        NatsConnection connection,
        NatsNames names,
        CancellationToken cancellationToken)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.Services.AddSingleton<INatsConnection>(connection);
            silo.AddNatsStreams(StreamProvider, (NatsStreamOptions options) =>
            {
                names.Configure(options);
                options.ProvisionStreams = true;
            });
            silo.AddMemoryGrainStorage("PubSubStore");
        });
        builder.ConfigureClient(client =>
        {
            client.Services.AddSingleton<INatsConnection>(connection);
            client.AddNatsStreams(StreamProvider, (NatsStreamOptions options) => names.Configure(options));
        });
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return cluster;
    }

    // Runs the relay, publishing through the cluster's client, until JetStream holds a number of messages and, when
    // given, a task completes; returns the messages.
    private static async Task<IReadOnlyList<INatsJSMsg<byte[]>>> RelayAndReadAsync(
        RelayJournal journal,
        IJournalEventPublisher publisher,
        NatsConnection connection,
        NatsNames names,
        int count,
        CancellationToken cancellationToken,
        Task? until = null)
    {
        await using var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(journal.Time)
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => publisher)
                .UseStrategy(_ => journal.CreateStrategy(Relay)))
            .BuildServiceProvider();
        var service = services.GetServices<IHostedService>().Single();
        await using var pump = new ClockPump(journal.Time, cancellationToken);
        await service.StartAsync(cancellationToken);
        try
        {
            var messages = await ReadAsync(connection, names, count, cancellationToken);
            if (until is not null)
            {
                await until.WaitAsync(cancellationToken);
            }

            return messages;
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    // Reads a number of messages from the test's JetStream stream, in the stream's order.
    private static async Task<IReadOnlyList<INatsJSMsg<byte[]>>> ReadAsync(
        NatsConnection connection,
        NatsNames names,
        int count,
        CancellationToken cancellationToken)
    {
        var consumer = await new NatsJSContext(connection).CreateOrderedConsumerAsync(
            names.Stream,
            cancellationToken: cancellationToken);
        var messages = new List<INatsJSMsg<byte[]>>();
        await foreach (var message in consumer.ConsumeAsync<byte[]>(cancellationToken: cancellationToken))
        {
            messages.Add(message);
            if (messages.Count == count)
            {
                break;
            }
        }

        return messages;
    }

    // The JetStream streams, subjects, and consumers of one test, apart from every other test's on the server.
    private sealed record NatsNames(string Test)
    {
        public string Stream => $"EVENTS_{Test.ToUpperInvariant()}";

        public string SubjectPrefix => $"events_{Test}";

        public void Configure(NatsStreamOptions options)
        {
            options.TypePrefix = TypePrefix;
            options.StreamName = Stream;
            options.SubjectPrefix = SubjectPrefix;
            options.ConsumerPrefix = $"cairn_{Test}";
            options.DeadLetterStreamName = $"DLQ_{Test.ToUpperInvariant()}";
            options.DeadLetterSubjectPrefix = $"dlq_{Test}";
            options.PartitionCount = 4;
        }
    }

    // A publisher that records each batch it publishes, and each failure.
    private sealed class ObservingPublisher(IJournalEventPublisher inner) : IJournalEventPublisher
    {
        private readonly ConcurrentQueue<IReadOnlyList<RelayedEvent>> _published = new();
        private readonly TaskCompletionSource<Exception> _firstFailure = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<IReadOnlyList<RelayedEvent>> Published => [.. _published];

        public Task<Exception> FirstFailure => _firstFailure.Task;

        public async Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken)
        {
            try
            {
                await inner.PublishAsync(aggregateType, events, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _firstFailure.TrySetResult(exception);
                throw;
            }

            _published.Enqueue(events);
        }
    }

    // A client-side subscriber to one stream, which completes All once it has received a number of events.
    private sealed class Subscriber
    {
        private readonly List<CloudEvent> _received = [];
        private readonly TaskCompletionSource _all = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly int _expected;
        private StreamSubscriptionHandle<CloudEvent>? _handle;

        private Subscriber(int expected) => _expected = expected;

        public Task All => _all.Task;

        public static async Task<Subscriber> SubscribeAsync(InProcessTestCluster cluster, StreamId streamId, int expected)
        {
            var subscriber = new Subscriber(expected);
            var stream = cluster.Client.GetStreamProvider(StreamProvider).GetStream<CloudEvent>(streamId);
            subscriber._handle = await stream.SubscribeAsync((item, _) => subscriber.OnNext(item));
            return subscriber;
        }

        public async Task<IReadOnlyList<CloudEvent>> UnsubscribeAsync()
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

        private Task OnNext(CloudEvent item)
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
