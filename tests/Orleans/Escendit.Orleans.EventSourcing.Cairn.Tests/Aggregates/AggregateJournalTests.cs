// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Xunit;

/// <summary>
/// Tests how an aggregate's raised events are written to the journal, and how its stored events are read, upcast,
/// and folded.
/// </summary>
public class AggregateJournalTests
{
    private const string Source = "/sales/order-service";

    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    private static readonly JournalStreamId Stream = new(SalesOrderRegistration.AggregateType, "org-01", "order-0001");

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private static readonly Guid Correlation = Guid.Parse("01940000-0000-7000-9000-000000000001");

    /// <summary>
    /// A raised event is written with its metadata, the silo's source, and its registered type and dataschema; its
    /// data is its source-generated JSON.
    /// </summary>
    [Fact]
    public void GivenARaisedEventWhenPreparingThenItIsWrittenAsStored()
    {
        var placed = new OrderPlaced(120.50m, "EUR", "po-01");

        var @event = Journal().Prepare(Record(placed));

        Assert.Equal(SequentialJournalEventIdGenerator.Id(1), @event.Id);
        Assert.Equal(Source, @event.Source);
        Assert.Equal(SalesOrderRegistration.PlacedType, @event.Type);
        Assert.Equal(SalesOrderRegistration.PlacedSchema, @event.DataSchema);
        Assert.Equal("application/json", @event.DataContentType);
        Assert.Equal(
            """{"amount":120.50,"currency":"EUR","reference":"po-01"}""",
            Encoding.UTF8.GetString(@event.Data!.Value.Span));
        Assert.Equal((Now, Now), (@event.OccurredAt, @event.RaisedAt));
        Assert.Equal(("app_user", "user-01"), (@event.AuthType, @event.AuthId));
        Assert.Equal((Correlation, (Guid?)null), (@event.CorrelationId, @event.CausationId));
        Assert.Equal((TraceParent, (string?)null), (@event.TraceParent, @event.TraceState));
        Assert.Null(@event.PartitionKey);
        Assert.Null(@event.DataRef);
    }

    /// <summary>
    /// An event recorded for another organization than the aggregate's is rejected.
    /// </summary>
    [Fact]
    public void GivenAnEventOfAnotherOrganizationWhenPreparingThenThrows()
    {
        var recorded = Record(new OrderPlaced(1m, "EUR"), organization: "org-02");

        var exception = Assert.Throws<InvalidOperationException>(() => Journal().Prepare(recorded));

        Assert.Contains("'org-02'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event whose type isn't registered is rejected.
    /// </summary>
    [Fact]
    public void GivenAnUnregisteredEventWhenPreparingThenThrows()
    {
        var journal = Journal(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema));

        var exception = Assert.Throws<InvalidOperationException>(
            () => journal.Prepare(Record(new OrderLineAdded("sku-1", 1))));

        Assert.Contains(typeof(OrderLineAdded).ToString(), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Metadata the journal store would reject is rejected when the event is raised, naming the attribute.
    /// </summary>
    [Fact]
    public void GivenUnstorableMetadataWhenPreparingThenThrowsNamingTheAttribute()
    {
        var recorded = Record(new OrderPlaced(1m, "EUR"), authType: "app user");

        var exception = Assert.Throws<InvalidOperationException>(() => Journal().Prepare(recorded));

        Assert.Contains(nameof(JournalEvent.AuthType), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Events are appended after the aggregate's version, written once: a prepared event is appended as it was
    /// prepared.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPreparedEventsWhenAppendingThenTheyAreStoredAsPrepared()
    {
        var store = new InMemoryJournalStore();
        var journal = Journal();
        var placed = Record(new OrderPlaced(1m, "EUR"));
        var prepared = journal.Prepare(placed);
        var line = Record(new OrderLineAdded("sku-1", 2), id: 2);

        var appended = await journal.AppendAsync(store, [placed, line], 0, TestContext.Current.CancellationToken);

        Assert.True(appended);
        Assert.Collection(
            store[Stream],
            first => Assert.Same(prepared, first.Event),
            second => Assert.Equal(SalesOrderRegistration.LineAddedType, second.Event.Type));
    }

    /// <summary>
    /// A conflict is passed on as <see langword="false"/>, and nothing is stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStaleVersionWhenAppendingThenReturnsFalse()
    {
        var store = new InMemoryJournalStore();
        var journal = Journal();
        await journal.AppendAsync(store, [Record(new OrderPlaced(1m, "EUR"))], 0, TestContext.Current.CancellationToken);

        var appended = await journal.AppendAsync(
            store,
            [Record(new OrderLineAdded("sku-1", 2), id: 2)],
            0,
            TestContext.Current.CancellationToken);

        Assert.False(appended);
        Assert.Single(store[Stream]);
    }

    /// <summary>
    /// An event of another organization is never appended.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnEventOfAnotherOrganizationWhenAppendingThenThrowsAndStoresNothing()
    {
        var store = new InMemoryJournalStore();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Journal().AppendAsync(
            store,
            [Record(new OrderPlaced(1m, "EUR"), organization: "org-02")],
            0,
            TestContext.Current.CancellationToken));

        Assert.Empty(store.Appends);
    }

    /// <summary>
    /// The stored events are read, upcast, and folded in version order: a v1 <c>placed</c> becomes the current shape.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoredFixturesWhenReadingThenFoldsThemUpcastIntoTheState()
    {
        var store = new InMemoryJournalStore();
        foreach (var fixture in EventFixture.LoadAll(SalesOrderRegistration.AggregateType).Where(IsOfStream))
        {
            store.Seed(fixture.Stream, fixture.Recorded);
        }

        var (version, state) = await Journal().ReadAsync(store, Apply, JournalReadReason.Activation, TestContext.Current.CancellationToken);

        Assert.Equal(2, version);
        Assert.True(state.Placed);
        Assert.Equal((120.50m, SalesOrderUpcasters.DefaultCurrency, 3), (state.Amount, state.Currency, state.Quantity));
    }

    /// <summary>
    /// An aggregate with no events is at version 0, in its initial state.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoStoredEventsWhenReadingThenReturnsTheInitialState()
    {
        var (version, state) = await Journal().ReadAsync(
            new InMemoryJournalStore(),
            Apply,
            JournalReadReason.Activation,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, version);
        Assert.False(state.Placed);
    }

    /// <summary>
    /// A stream with a gap in its versions isn't folded: the state would be wrong.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAGapInTheVersionsWhenReadingThenThrows()
    {
        var store = new InMemoryJournalStore();
        var line = EventFixture.Load(SalesOrderRegistration.AggregateType, "com.example.sales.order.line-added.v1.0.json");
        store.Seed(line.Stream, line.Recorded);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Journal().ReadAsync(store, Apply, JournalReadReason.Activation, TestContext.Current.CancellationToken));

        Assert.Contains("version 2", exception.Message, StringComparison.Ordinal);
    }

    private static bool IsOfStream(EventFixture fixture) => fixture.Stream == Stream;

    private static void Apply(SalesOrderState state, SalesOrderEvent @event) => state.Apply(@event);

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> Journal(
        Action<JournalAggregateBuilder>? configure = null) =>
        new(Stream, SalesOrderRegistrations.Registry(configure), Source, DiscardedTelemetry.Instance);

    private static Recorded<SalesOrderEvent> Record(
        SalesOrderEvent @event,
        int id = 1,
        string organization = "org-01",
        string authType = "app_user") =>
        new()
        {
            Event = @event,
            Id = SequentialJournalEventIdGenerator.Id(id),
            Organization = organization,
            OccurredAt = Now,
            RaisedAt = Now,
            AuthType = authType,
            AuthId = "user-01",
            CorrelationId = Correlation,
            TraceParent = TraceParent,
        };
}
