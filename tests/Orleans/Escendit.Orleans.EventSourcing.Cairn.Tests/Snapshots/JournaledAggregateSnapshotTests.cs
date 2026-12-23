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
    /// Snapshots registered with another state than the grain's fail the activation, before the state is read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsOfAnotherStateWhenTheGrainActivatesThenTheActivationFails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await using var cluster = await StartAsync(
            store,
            aggregate =>
            {
                SalesOrderRegistration.Configure(aggregate);
                aggregate.WithSnapshots(ContractJson.Default.PlainState, stateVersion: 1);
            },
            cancellationToken);

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-01").GetView(cancellationToken));

        Assert.Contains(nameof(PlainState), exception.Message, StringComparison.Ordinal);
        Assert.Empty(store.ReadsAfter);
    }

    private static Task<InProcessTestCluster> StartAsync(
        InMemoryJournalStore store,
        int every,
        CancellationToken cancellationToken) =>
        StartAsync(store, aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every), cancellationToken);

    private static async Task<InProcessTestCluster> StartAsync(
        InMemoryJournalStore store,
        Action<JournalAggregateBuilder> configure,
        CancellationToken cancellationToken)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services
                .AddSingleton<IJournalStore>(store)
                .AddSingleton<IJournalSnapshotStore>(store)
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
        List<Recorded<SalesOrderEvent>> events = [Record(new OrderPlaced(80.00m, "CHF"), 1)];
        for (var i = 0; i < lines; i++)
        {
            events.Add(Record(new OrderLineAdded($"sku-{i}", 1), i + 2));
        }

        Assert.True(await journal.AppendAsync(store, events, 0, cancellationToken));
    }

    private static Recorded<SalesOrderEvent> Record(SalesOrderEvent @event, int id) => new()
    {
        Event = @event,
        Id = SequentialJournalEventIdGenerator.Id(id),
        Organization = Stream.Organization,
        OccurredAt = Now,
        RaisedAt = Now,
        AuthType = "app_user",
        AuthId = "user-01",
    };
}
