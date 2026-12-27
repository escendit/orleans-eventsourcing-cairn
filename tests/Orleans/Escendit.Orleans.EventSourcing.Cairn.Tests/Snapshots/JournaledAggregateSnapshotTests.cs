// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots;

using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

/// <summary>
/// Tests the snapshots of a journal aggregate on a silo, on a journal in memory: the activation that starts from one,
/// and when one is taken.
/// </summary>
public class JournaledAggregateSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    private static readonly JournalStreamId Stream = new(SalesOrderRegistration.AggregateType, "org-01", "order-01");

    /// <summary>
    /// An activation starts from the stream's usable snapshot, and reads and folds only the events after it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAUsableSnapshotWhenTheGrainActivatesThenItStartsFromTheSnapshot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 3, cancellationToken);
        var snapshotted = new SalesOrderState { Placed = true, Amount = 80.00m, Currency = "CHF", Quantity = 100 };
        store.SeedSnapshot(Stream, Snapshot(2, snapshotted), store[Stream][1].Event.Id);
        await using var cluster = await StartAsync(store, every: 100, cancellationToken);

        var view = await cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-01").GetView(cancellationToken);

        Assert.Equal(new SalesOrderView(4, true, 80.00m, "CHF", 102), view);
        Assert.Equal([(Stream, 2)], store.ReadsAfter);
    }

    /// <summary>
    /// Snapshots registered with another state than the grain's stop the silo when it starts, before any grain is
    /// activated or any state is read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsOfAnotherStateWhenTheSiloStartsThenItFails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => StartAsync(
            store,
            aggregate =>
            {
                SalesOrderRegistration.Configure(aggregate);
                aggregate.WithSnapshots(ContractJson.Default.PlainState, stateVersion: 1);
            },
            cancellationToken));

        Assert.Contains($"registers snapshots of {typeof(PlainState)}", exception.ToString(), StringComparison.Ordinal);
        Assert.Empty(store.ReadsAfter);
    }

    /// <summary>
    /// A command that brings the aggregate <c>every</c> events past its last snapshot writes one, of the confirmed
    /// state at the confirmed version, before the call returns.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACommandReachingEveryWhenItIsConfirmedThenASnapshotIsWrittenBeforeTheCallReturns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await using var cluster = await StartAsync(store, every: 3, cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        var beforeEvery = store.SnapshotWrites.Count;
        await order.AddLine("sku-2", 3, cancellationToken);

        Assert.Equal(0, beforeEvery);
        var write = Assert.Single(store.SnapshotWrites);
        Assert.Equal((3, true), (write.Snapshot.Version, write.Result));
        var expected = Snapshot(3, new SalesOrderState { Placed = true, Amount = 80.00m, Currency = "CHF", Quantity = 5 });
        Assert.Equal(expected with { Data = write.Snapshot.Data }, write.Snapshot);
        Assert.Equal(
            """{"placed":true,"amount":80.00,"currency":"CHF","quantity":5}""",
            System.Text.Encoding.UTF8.GetString(write.Snapshot.Data.Span));
    }

    /// <summary>
    /// After a snapshot, the next one is taken <c>every</c> events later, not before.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenASnapshotWhenCommandsGoOnThenTheNextIsTakenEveryEventsLater()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await using var cluster = await StartAsync(store, every: 2, cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        for (var i = 0; i < 4; i++)
        {
            await order.AddLine($"sku-{i}", 1, cancellationToken);
        }

        Assert.Equal([2, 4], store.SnapshotWrites.Select(write => write.Snapshot.Version));
    }

    /// <summary>
    /// A snapshot write that fails is logged, and the command still succeeds, with its events stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFailingSnapshotWriteWhenACommandReachesEveryThenTheCommandSucceeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        using var logs = new RecordingLoggerProvider();
        await using var cluster = await StartAsync(
            store,
            new FlakySnapshotStore(store, failingWrites: int.MaxValue),
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 1),
            logs,
            cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);

        Assert.Equal(1, (await order.GetView(cancellationToken)).Version);
        Assert.Single(store[Stream]);
        Assert.Contains(
            logs.Entries,
            entry => entry.Level == LogLevel.Warning
                && entry.Message.Contains("couldn't be written", StringComparison.Ordinal)
                && entry.Message.Contains("'sales.order'", StringComparison.Ordinal));
    }

    /// <summary>
    /// An activation that replays at least <c>every</c> events writes the snapshot that heals it in the background;
    /// the test waits for the write, never on a delay.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenALongReplayWhenTheGrainActivatesThenTheSnapshotIsWrittenInTheBackground()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 3, cancellationToken);
        var snapshots = new SignallingSnapshotStore(store);
        await using var cluster = await StartAsync(
            store,
            snapshots,
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 3),
            null,
            cancellationToken);

        var view = await Order(cluster).GetView(cancellationToken);
        var write = await snapshots.NextWriteAsync(cancellationToken);

        Assert.Equal(4, view.Version);
        Assert.Equal((Stream, 4, true), (write.Stream, write.Snapshot.Version, write.Written));
        Assert.Equal(4, store.SnapshotOf(Stream)?.Version);
    }

    /// <summary>
    /// While the background write runs, a command doesn't write the same snapshot again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenABackgroundWriteRunningWhenACommandFollowsThenItDoesntWriteAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 2, cancellationToken);
        var snapshots = new SignallingSnapshotStore(store);
        snapshots.Hold();
        await using var cluster = await StartAsync(
            store,
            snapshots,
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 3),
            null,
            cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.AddLine("sku-9", 1, cancellationToken);
        var writesWhileHeld = store.SnapshotWrites.Count;
        snapshots.Release();
        var write = await snapshots.NextWriteAsync(cancellationToken);

        Assert.Equal(0, writesWhileHeld);
        Assert.Equal(3, write.Snapshot.Version);
        Assert.Single(store.SnapshotWrites);
    }

    /// <summary>
    /// A background write that failed doesn't count: the next command writes the snapshot, and waits for it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFailedBackgroundWriteWhenACommandFollowsThenItWritesTheSnapshot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 2, cancellationToken);
        var snapshots = new SignallingSnapshotStore(new FlakySnapshotStore(store, failingWrites: 1));
        await using var cluster = await StartAsync(
            store,
            snapshots,
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 3),
            null,
            cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.GetView(cancellationToken);
        var failed = await snapshots.NextWriteAsync(cancellationToken);

        await order.AddLine("sku-9", 1, cancellationToken);

        Assert.Equal((3, false), (failed.Snapshot.Version, failed.Written));
        Assert.Equal(4, Assert.Single(store.SnapshotWrites).Snapshot.Version);
    }

    /// <summary>
    /// <c>TakeSnapshot</c> writes the confirmed state now, whatever <c>every</c>, and counts as the last snapshot:
    /// the next is <c>every</c> events after it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTakeSnapshotWhenCalledThenWritesNowAndCountsFromIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await using var cluster = await StartAsync(store, every: 3, cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.TakeSnapshot(cancellationToken);
        await order.TakeSnapshot(cancellationToken);
        await order.AddLine("sku-1", 1, cancellationToken);
        await order.AddLine("sku-2", 1, cancellationToken);
        var beforeEvery = store.SnapshotWrites.Count;
        await order.AddLine("sku-3", 1, cancellationToken);

        Assert.Equal(1, beforeEvery);
        Assert.Equal([1, 4], store.SnapshotWrites.Select(write => write.Snapshot.Version));
    }

    /// <summary>
    /// Without snapshots registered, commands and <c>TakeSnapshot</c> write none, and need no snapshot store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoSnapshotsWhenTakingOneThenNothingIsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await using var cluster = await StartAsync(store, null, SalesOrderRegistration.Configure, null, cancellationToken);
        var order = Order(cluster);
        JournalRequestContext.SetActor("app_user", "user-01");

        await order.Place(80.00m, "CHF", cancellationToken);
        await order.TakeSnapshot(cancellationToken);

        Assert.Empty(store.SnapshotWrites);
        Assert.Empty(store.ReadsAfter);
    }

    private static ISalesOrderGrain Order(InProcessTestCluster cluster) =>
        cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-01");

    private static Task<InProcessTestCluster> StartAsync(
        InMemoryJournalStore store,
        int every,
        CancellationToken cancellationToken) =>
        StartAsync(store, aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every), cancellationToken);

    private static Task<InProcessTestCluster> StartAsync(
        InMemoryJournalStore store,
        Action<JournalAggregateBuilder> configure,
        CancellationToken cancellationToken) =>
        StartAsync(store, store, configure, null, cancellationToken);

    private static async Task<InProcessTestCluster> StartAsync(
        InMemoryJournalStore store,
        IJournalSnapshotStore? snapshotStore,
        Action<JournalAggregateBuilder> configure,
        RecordingLoggerProvider? logs,
        CancellationToken cancellationToken)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services.AddSingleton<IJournalStore>(store);
            if (snapshotStore is not null)
            {
                silo.Services.AddSingleton(snapshotStore);
            }

            if (logs is not null)
            {
                silo.Services.AddSingleton<ILoggerProvider>(logs);
            }

            silo.Services
                .AddSingleton<TimeProvider>(new FixedTimeProvider(Now))
                .AddSingleton<IJournalEventIdGenerator>(new SequentialJournalEventIdGenerator())
                .AddSingleton<IJournalValidator>(new FakeJournalValidator().Returns())
                .AddSingleton<IJournalSnapshotValidator>(new FakeJournalSnapshotValidator().Returns())
                .AddJournalAggregate<SalesOrderGrain>(configure);
            silo.AddEventJournal(options => options.Source = "/sales/order-service");
        });
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return cluster;
    }

    private static JournalSnapshot Snapshot(int version, SalesOrderState state) =>
        new(
            version,
            1,
            StateContractHash.Compute(SalesOrderJson.Default.SalesOrderState),
            JsonSerializer.SerializeToUtf8Bytes(state, SalesOrderJson.Default.SalesOrderState));

    // An order placed, then the given number of lines of quantity 1, as stored events.
    private static async Task SeedAsync(InMemoryJournalStore store, int lines, CancellationToken cancellationToken)
    {
        var journal = new AggregateJournal<SalesOrderState, SalesOrderEvent>(
            Stream,
            SalesOrderRegistrations.Registry(),
            "/sales/order-service",
            DiscardedTelemetry.Instance);
        List<IJournalEnvelope<SalesOrderEvent>> events = [Record(new OrderPlaced(80.00m, "CHF"), 1)];
        for (var i = 0; i < lines; i++)
        {
            events.Add(Record(new OrderLineAdded($"sku-{i}", 1), i + 2));
        }

        Assert.True(await journal.AppendAsync(store, events, 0, cancellationToken));
    }

    private static IJournalEnvelope<SalesOrderEvent> Record(SalesOrderEvent @event, int id) =>
        new JournalEnvelope<SalesOrderEvent>
        {
            Data = @event,
            Id = SequentialJournalEventIdGenerator.Id(id),
            Organization = Stream.Organization,
            OccurredAt = Now,
            RaisedAt = Now,
            AuthType = "app_user",
            AuthId = "user-01",
        };
}
