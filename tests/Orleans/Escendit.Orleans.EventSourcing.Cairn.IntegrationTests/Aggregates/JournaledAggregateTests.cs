// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.Runtime;
using Xunit;

/// <summary>
/// Tests a journal aggregate on a silo: activation, commands, deactivation and replay, and a command that loses a
/// conflict, under <c>CustomStorage</c> on PostgreSQL and, where the behaviour must match, under <c>LogStorage</c>.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournaledAggregateTests(PostgreSqlContainerFixture postgres)
{
    private static readonly Guid Correlation = Guid.Parse("01940000-0000-7000-9000-000000000001");

    /// <summary>
    /// Gets both providers.
    /// </summary>
    /// <value>The providers.</value>
    public static TheoryData<JournalProvider> Providers { get; } =
        [JournalProvider.CustomStorage, JournalProvider.LogStorage];

    /// <summary>
    /// A new aggregate activates with its initial state, at version 0.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenANewAggregateWhenActivatingThenItIsEmptyAtVersionZero(JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("new", provider), cancellationToken);

        var snapshot = await silo.Order("org-01/order-new").GetSnapshot(cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(0, false, 0m, null, 0), snapshot);
    }

    /// <summary>
    /// After deactivation, the next call activates the aggregate again, and it replays to the same state and version.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenCommandsWhenTheGrainIsReactivatedThenItReplaysTheSameStateAndVersion(JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("replay", provider), cancellationToken);
        var order = silo.Order("org-01/order-replay");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        await order.AddLine("sku-2", 3, cancellationToken);
        var before = await order.GetSnapshot(cancellationToken);

        await order.Deactivate(cancellationToken);
        var after = await order.GetSnapshot(cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(3, true, 80.00m, "CHF", 5), before);
        Assert.Equal(before, after);
    }

    /// <summary>
    /// A command's event is stored with the metadata created when it was raised: the id from the generator, the
    /// clock's time in UTC microseconds, the silo's source, the actor, and the correlation id from the call.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACommandWhenItIsStoredThenTheRowHoldsItsMetadata()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_metadata",
            cancellationToken);
        JournalRequestContext.SetActor("app_user", "user-01");
        RequestContext.Set(JournalRequestContext.CorrelationId, Correlation);

        await silo.Order("org-01/order-metadata").Place(120.50m, "EUR", cancellationToken);

        var stored = Assert.Single(await silo.ReadAsync("order-metadata", cancellationToken));
        var @event = stored.Event;
        Assert.Equal(1, stored.Version);
        Assert.Equal(SequentialJournalEventIdGenerator.Id(1), @event.Id);
        Assert.Equal(AggregateSilo.Source, @event.Source);
        Assert.Equal(SalesOrderRegistration.PlacedType, @event.Type);
        Assert.Equal(SalesOrderRegistration.PlacedSchema, @event.DataSchema);
        Assert.Equal("application/json", @event.DataContentType);
        Assert.Equal("""{"amount":120.50,"currency":"EUR"}""", Encoding.UTF8.GetString(@event.Data!.Value.Span));
        Assert.Equal((AggregateSilo.StoredNow, AggregateSilo.StoredNow), (@event.OccurredAt, @event.RaisedAt));
        Assert.Equal(("app_user", "user-01"), (@event.AuthType, @event.AuthId));
        Assert.Equal(Correlation, @event.CorrelationId);
    }

    /// <summary>
    /// An event stored as an older major is upcast when the aggregate replays it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoredV1EventWhenActivatingThenItIsReplayedUpcast()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_upcast",
            cancellationToken);
        await silo.Store.AppendAsync(
            AggregateSilo.Stream("order-upcast"),
            0,
            [StoredEvent(901, "com.example.sales.order.placed.v1", """{"amount":120.50}""")],
            cancellationToken);

        var snapshot = await silo.Order("org-01/order-upcast").GetSnapshot(cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(1, true, 120.50m, SalesOrderUpcasters.DefaultCurrency, 0), snapshot);
    }

    /// <summary>
    /// A command that loses a conflict reloads and runs again on the current state, which rejects it: the caller sees
    /// the rejection, and nothing of the command is stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnotherWriterPlacedTheOrderWhenPlacingThenTheRerunRejectsItOnTheCurrentState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_conflict_rejected",
            cancellationToken);
        var order = silo.Order("org-01/order-rejected");
        JournalRequestContext.SetActor("app_user", "user-01");
        Assert.Equal(0, (await order.GetSnapshot(cancellationToken)).Version);
        await silo.Store.AppendAsync(
            AggregateSilo.Stream("order-rejected"),
            0,
            [StoredEvent(901, SalesOrderRegistration.PlacedType, """{"amount":10,"currency":"USD"}""")],
            cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => order.Place(80.00m, "CHF", cancellationToken));

        Assert.Equal(SalesOrderGrain.AlreadyPlaced, exception.Message);
        Assert.Equal(new SalesOrderSnapshot(1, true, 10m, "USD", 0), await order.GetSnapshot(cancellationToken));
        Assert.Equal(StoredId(901), Assert.Single(await silo.ReadAsync("order-rejected", cancellationToken)).Event.Id);
    }

    /// <summary>
    /// A command that loses a conflict reloads and runs again on the current state, which accepts it: its event is
    /// stored after the other writer's.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnotherWriterAddedALineWhenAddingALineThenTheRerunIsAcceptedAfterIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_conflict_accepted",
            cancellationToken);
        var order = silo.Order("org-01/order-accepted");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        await silo.Store.AppendAsync(
            AggregateSilo.Stream("order-accepted"),
            1,
            [StoredEvent(901, SalesOrderRegistration.LineAddedType, """{"sku":"sku-9","quantity":4}""")],
            cancellationToken);

        await order.AddLine("sku-1", 2, cancellationToken);

        Assert.Equal(new SalesOrderSnapshot(3, true, 80.00m, "CHF", 6), await order.GetSnapshot(cancellationToken));
        var stored = await silo.ReadAsync("order-accepted", cancellationToken);
        Assert.Equal(
            [SequentialJournalEventIdGenerator.Id(1), StoredId(901), SequentialJournalEventIdGenerator.Id(3)],
            stored.Select(recorded => recorded.Event.Id));
    }

    /// <summary>
    /// A grain key without an organization fails the activation, under either provider.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenAKeyWithoutOrganizationWhenCallingThenTheActivationFails(JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("no_org", provider), cancellationToken);

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => silo.Order("order-no-organization").GetSnapshot(cancellationToken));

        Assert.Contains(
            Chain(exception),
            inner => inner.Message.Contains("'<organization>/<aggregate-id>'", StringComparison.Ordinal));
    }

    /// <summary>
    /// A command called without an actor is rejected before anything is raised, under either provider.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenNoActorWhenRunningACommandThenItIsRejectedAndNothingIsRaised(JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("no_actor", provider), cancellationToken);
        var order = silo.Order("org-01/order-no-actor");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => order.Place(80.00m, "CHF", cancellationToken));

        Assert.Contains(nameof(JournalRequestContext.SetActor), exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, (await order.GetSnapshot(cancellationToken)).Version);
    }

    /// <summary>
    /// A command whose event the journal store would reject, here for an actor type set straight in the
    /// <c>RequestContext</c> with white space, fails the command instead of leaving the grain retrying its append, under
    /// either provider. The grain then takes the next command.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(Providers))]
    public async Task GivenAnUnstorableActorWhenRunningACommandThenItFailsAndTheGrainTakesTheNext(JournalProvider provider)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(postgres, provider, Database("unstorable", provider), cancellationToken);
        var order = silo.Order("org-01/order-unstorable");
        RequestContext.Set(JournalRequestContext.AuthType, "app user");
        RequestContext.Set(JournalRequestContext.AuthId, "user-01");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => order.Place(80.00m, "CHF", cancellationToken));

        Assert.Contains("AuthType", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, (await order.GetSnapshot(cancellationToken)).Version);
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        Assert.Equal(1, (await order.GetSnapshot(cancellationToken)).Version);
    }

    /// <summary>
    /// The trace context in the call's <c>RequestContext</c> is stored with the event.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenATraceContextWhenACommandIsStoredThenTheRowHoldsIt()
    {
        const string traceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_trace",
            cancellationToken);
        JournalRequestContext.SetActor("app_user", "user-01");
        RequestContext.Set(JournalRequestContext.TraceParent, traceParent);
        RequestContext.Set(JournalRequestContext.TraceState, "vendor=value");

        await silo.Order("org-01/order-trace").Place(120.50m, "EUR", cancellationToken);

        var @event = Assert.Single(await silo.ReadAsync("order-trace", cancellationToken)).Event;
        Assert.Equal((traceParent, "vendor=value"), (@event.TraceParent, @event.TraceState));
    }

    /// <summary>
    /// The trace context is optional: one that can't be stored is dropped, and the command's event is stored without
    /// it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnUnusableTraceContextWhenACommandIsStoredThenTheRowHasNone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await AggregateSilo.StartAsync(
            postgres,
            JournalProvider.CustomStorage,
            "aggregate_bad_trace",
            cancellationToken);
        JournalRequestContext.SetActor("app_user", "user-01");
        RequestContext.Set(JournalRequestContext.TraceParent, "not a trace parent");
        RequestContext.Set(JournalRequestContext.TraceState, "vendor=value");

        await silo.Order("org-01/order-bad-trace").Place(120.50m, "EUR", cancellationToken);

        var @event = Assert.Single(await silo.ReadAsync("order-bad-trace", cancellationToken)).Event;
        Assert.Null(@event.TraceParent);
        Assert.Null(@event.TraceState);
    }

    private static string Database(string test, JournalProvider provider) =>
        $"aggregate_{test}_{(provider == JournalProvider.CustomStorage ? "custom" : "log")}";

    private static Guid StoredId(int number) => Guid.Parse($"01940000-0000-7000-b000-{number:D12}");

    // An event another writer appends, with metadata of its own.
    private static JournalEvent StoredEvent(int number, string type, string data) => new()
    {
        Id = StoredId(number),
        Source = "/sales/other-writer",
        Type = type,
        DataContentType = "application/json",
        Data = Encoding.UTF8.GetBytes(data),
        AuthType = "service_account",
        AuthId = "writer-01",
        OccurredAt = AggregateSilo.StoredNow,
        RaisedAt = AggregateSilo.StoredNow,
    };

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        Stack<Exception> pending = new([exception]);
        while (pending.TryPop(out var current))
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }
}
