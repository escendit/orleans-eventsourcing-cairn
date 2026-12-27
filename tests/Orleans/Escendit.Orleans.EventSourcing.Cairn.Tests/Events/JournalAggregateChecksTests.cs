// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;
using Xunit;

/// <summary>
/// Tests <see cref="JournalAggregateChecks"/>: each startup check, on its own, and that problems are reported
/// together.
/// </summary>
public class JournalAggregateChecksTests
{
    private const string NotAnAggregate = "isn't a JournaledAggregate<TState, TEvent>";

    private const string PlacedV1 = "com.example.sales.order.placed.v1";
    private const string PlacedV3 = "com.example.sales.order.placed.v3";

    /// <summary>
    /// A complete registration has no problem.
    /// </summary>
    [Fact]
    public void GivenTheSalesOrderRegistrationWhenCheckingThenFindsNoProblem()
    {
        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build()]);

        Assert.Empty(problems);
    }

    /// <summary>
    /// Two complete registrations of different aggregates have no problem.
    /// </summary>
    [Fact]
    public void GivenTwoCompleteAggregatesWhenCheckingThenFindsNoProblem()
    {
        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build(), CompleteWidget()]);

        Assert.Empty(problems);
    }

    /// <summary>
    /// A grain without <see cref="AggregateAttribute"/> has no stored aggregate type.
    /// </summary>
    [Fact]
    public void GivenAGrainWithoutAggregateWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<UnmarkedGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, typeof(UnmarkedGrain).FullName!, "has no [Aggregate]");
    }

    /// <summary>
    /// An aggregate type that holds white space is rejected.
    /// </summary>
    [Fact]
    public void GivenAnAggregateTypeWithWhiteSpaceWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<WhiteSpaceAggregateGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, "'sales order'", "empty or holds white space");
    }

    /// <summary>
    /// An empty aggregate type is rejected, like one that holds white space.
    /// </summary>
    [Fact]
    public void GivenAnEmptyAggregateTypeWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<EmptyAggregateGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, typeof(EmptyAggregateGrain).FullName!, "the aggregate type '' is empty");
    }

    /// <summary>
    /// When some of an assembly's types fail to load, the scan for events goes on with the ones that did, rather than
    /// failing the silo for a type that may not even be an event.
    /// </summary>
    [Fact]
    public void GivenAnAssemblyWithTypesThatFailToLoadWhenScanningThenReturnsTheOnesThatLoaded()
    {
        var assembly = new PartlyLoadableAssembly(typeof(WidgetCreated), typeof(WidgetRenamed));

        var types = JournalAggregateChecks.LoadableTypes(assembly);

        Assert.Equal([typeof(WidgetCreated), typeof(WidgetRenamed)], types);
    }

    /// <summary>
    /// A grain that isn't a <c>JournaledAggregate&lt;TState, TEvent&gt;</c> has no event base type.
    /// </summary>
    [Fact]
    public void GivenAGrainThatIsNotJournaledWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<NotJournaledGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Contains(problems, problem => problem.Contains(NotAnAggregate, StringComparison.Ordinal));
    }

    /// <summary>
    /// A plain <c>JournaledGrain&lt;TState, TEvent&gt;</c>, even with marked events, isn't a journal aggregate: its
    /// events would never reach the journal.
    /// </summary>
    [Fact]
    public void GivenAPlainJournaledGrainWhenCheckingThenReportsThatItIsNotAnAggregate()
    {
        var registration = SalesOrderRegistrations.Build<PlainJournaledGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, "'sales.plain'", NotAnAggregate);
    }

    /// <summary>
    /// A plain journaled grain whose events are <see cref="object"/> isn't a journal aggregate either.
    /// </summary>
    [Fact]
    public void GivenAGrainWithObjectEventsWhenCheckingThenReportsThatItIsNotAnAggregate()
    {
        var registration = SalesOrderRegistrations.Build<ObjectEventGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.untyped.created.v1", Schema("created")));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, "'catalog.untyped'", NotAnAggregate);
    }

    /// <summary>
    /// A plain journaled grain whose event base type lacks <see cref="IJournalEvent"/> isn't a journal aggregate; a
    /// journal aggregate's event base type always has it.
    /// </summary>
    [Fact]
    public void GivenAnEventBaseWithoutTheMarkerWhenCheckingThenReportsThatItIsNotAnAggregate()
    {
        var registration = SalesOrderRegistrations.Build<UnmarkedEventGrain>(_ => { });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, "'catalog.unmarked'", NotAnAggregate);
    }

    /// <summary>
    /// <see cref="IJournalEvent"/> itself isn't an event base type of the grain's own: every marked type would count
    /// as one of its events, and none would have to be registered.
    /// </summary>
    [Fact]
    public void GivenTheMarkerAsTheEventBaseWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<MarkerEventGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.marker.created.v1", Schema("created")));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(
            problems,
            "'catalog.marker'",
            $"its event type is {typeof(IJournalEvent)} itself");
    }

    /// <summary>
    /// An old major is only read and upcast, never raised, so it must not derive from the grain's event base type;
    /// it's reported as that, not as an unregistered event.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterSourceDerivedFromTheEventBaseWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<GadgetGrain>(aggregate => aggregate
            .WithEvent(
                GadgetJson.Default.GadgetCreated,
                "com.example.catalog.gadget.created.v2",
                "https://example.com/schemas/catalog/gadget/created/v2.0.json")
            .WithUpcaster<GadgetCreatedV1, GadgetCreated>(
                GadgetJson.Default.GadgetCreatedV1,
                v1 => new GadgetCreated(v1.Name, "grey")));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(
            problems,
            "'catalog.gadget'",
            $"the upcaster source {typeof(GadgetCreatedV1)} derives from {typeof(GadgetEvent)}");
    }

    /// <summary>
    /// Every concrete type of the grain's event base type, in its assembly, must be registered.
    /// </summary>
    [Fact]
    public void GivenAnUnregisteredEventTypeWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", Schema("created")));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, "'catalog.widget'", $"the event type {typeof(WidgetRenamed)} isn't registered");
    }

    /// <summary>
    /// A registered event must be one of the grain's events.
    /// </summary>
    [Fact]
    public void GivenAnEventOutsideTheEventBaseWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", Schema("created"));
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"the event {typeof(WidgetCreated)}", $"isn't a {typeof(SalesOrderEvent)}");
    }

    /// <summary>
    /// A grain whose <c>Apply</c> the Cairn source generator wrote can't fold an event declared outside its event base
    /// type's assembly: the generator never saw it, so the dispatch has no case for it.
    /// </summary>
    [Fact]
    public void GivenAGeneratedApplyAndAnEventFromAnotherAssemblyWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build<SalesOrderTwinGrain>(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithEvent(ForeignJson.Default.ForeignOrderNoted, "com.example.sales.order.noted.v1", "https://example.com/schemas/sales/order/noted/v1.0.json");
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(
            problems,
            $"the event {typeof(ForeignOrderNoted)} isn't in the assembly of {typeof(SalesOrderEvent)}",
            "override Apply");
    }

    /// <summary>
    /// A grain that writes its own <c>Apply</c> may fold events from any assembly.
    /// </summary>
    [Fact]
    public void GivenAHandWrittenApplyAndAnEventFromAnotherAssemblyWhenCheckingThenFindsNoProblem()
    {
        var registration = SalesOrderRegistrations.Build<HandWrittenSalesOrderGrain>(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithEvent(ForeignJson.Default.ForeignOrderNoted, "com.example.sales.order.noted.v1", "https://example.com/schemas/sales/order/noted/v1.0.json");
        });

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Empty(problems);
    }

    /// <summary>
    /// A current v2 without an upcaster has no path from v1.
    /// </summary>
    [Fact]
    public void GivenAV2EventWithoutAnUpcasterWhenCheckingThenReportsNoPathFromV1()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"no upcaster path from '{PlacedV1}'", $"to '{SalesOrderRegistration.PlacedType}'");
    }

    /// <summary>
    /// A current v3 with only the step from v2 still has no path from v1.
    /// </summary>
    [Fact]
    public void GivenAV3EventWithOnlyTheStepFromV2WhenCheckingThenReportsNoPathFromV1()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedV3, SalesOrderRegistration.PlacedSchema)
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema)
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2));

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"no upcaster path from '{PlacedV1}'", $"to '{PlacedV3}'");
    }

    /// <summary>
    /// An upcaster whose target is neither an event nor upcast further is reported.
    /// </summary>
    [Fact]
    public void GivenADanglingUpcasterWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithUpcaster<WidgetCreated, WidgetRenamed>(WidgetJson.Default.WidgetCreated, created => new WidgetRenamed(created.Name));
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"the upcaster from {typeof(WidgetCreated)}", "neither registered as an event nor upcast further");
    }

    /// <summary>
    /// Upcasters that lead back to their own source are reported as a cycle.
    /// </summary>
    [Fact]
    public void GivenUpcastersInACycleWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate
                .WithUpcaster<WidgetCreated, WidgetRenamed>(WidgetJson.Default.WidgetCreated, created => new WidgetRenamed(created.Name))
                .WithUpcaster<WidgetRenamed, WidgetCreated>(WidgetJson.Default.WidgetRenamed, renamed => new WidgetCreated(renamed.Name));
        });

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Equal(2, problems.Count(problem => problem.Contains("a cycle", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A chain longer than its target's major would store its source below v1.
    /// </summary>
    [Fact]
    public void GivenAChainBelowV1WhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithUpcaster<WidgetCreated, OrderLineAdded>(WidgetJson.Default.WidgetCreated, created => new OrderLineAdded(created.Name, 1));
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"the upcaster from {typeof(WidgetCreated)}", "below v1");
    }

    /// <summary>
    /// Two upcasters from one CLR type are ambiguous.
    /// </summary>
    [Fact]
    public void GivenTwoUpcastersFromOneTypeWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2);
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"{typeof(OrderPlacedV1)}", "has more than one upcaster");
    }

    /// <summary>
    /// A CLR type can't be both a current event and an older major.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterSourceThatIsAlsoAnEventWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithUpcaster<OrderLineAdded, OrderPlaced>(SalesOrderJson.Default.OrderLineAdded, line => new OrderPlaced(line.Quantity, "EUR"));
        });

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Contains(
            problems,
            problem => problem.Contains($"{typeof(OrderLineAdded)} is registered both as an event and as an upcaster's source", StringComparison.Ordinal));
    }

    /// <summary>
    /// A CLR type registered twice as an event is reported.
    /// </summary>
    [Fact]
    public void GivenAnEventRegisteredTwiceWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema);
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(problems, $"the event {typeof(OrderLineAdded)}", "is registered more than once");
    }

    /// <summary>
    /// One <c>type</c> mapped to two CLR types in one aggregate is reported, naming both.
    /// </summary>
    [Fact]
    public void GivenOneTypeForTwoEventsInOneAggregateWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.PlacedType, SalesOrderRegistration.LineAddedSchema)
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2));

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Contains(
            problems,
            problem => problem.Contains($"the type '{SalesOrderRegistration.PlacedType}' is mapped to more than one CLR type", StringComparison.Ordinal)
                && problem.Contains(typeof(OrderPlaced).FullName!, StringComparison.Ordinal)
                && problem.Contains(typeof(OrderLineAdded).FullName!, StringComparison.Ordinal));
    }

    /// <summary>
    /// One <c>type</c> mapped to two CLR types in two aggregates is reported too.
    /// </summary>
    [Fact]
    public void GivenOneTypeInTwoAggregatesWhenCheckingThenReportsIt()
    {
        var widget = SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, SalesOrderRegistration.LineAddedType, Schema("created"))
            .WithEvent(WidgetJson.Default.WidgetRenamed, "com.example.catalog.widget.renamed.v1", Schema("renamed")));

        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build(), widget]);

        AssertSingleProblem(
            problems,
            $"the type '{SalesOrderRegistration.LineAddedType}' is mapped to more than one CLR type",
            typeof(WidgetCreated).FullName!);
    }

    /// <summary>
    /// The stored type an upcaster's source gets from its chain counts as a mapping too.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterSourceWhoseTypeIsAnotherEventsWhenCheckingThenReportsIt()
    {
        var widget = SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, PlacedV1, Schema("created"))
            .WithEvent(WidgetJson.Default.WidgetRenamed, "com.example.catalog.widget.renamed.v1", Schema("renamed")));

        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build(), widget]);

        AssertSingleProblem(problems, $"the type '{PlacedV1}' is mapped to more than one CLR type", typeof(OrderPlacedV1).FullName!);
    }

    /// <summary>
    /// A grain registered twice is reported.
    /// </summary>
    [Fact]
    public void GivenAGrainRegisteredTwiceWhenCheckingThenReportsIt()
    {
        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build(), SalesOrderRegistrations.Build()]);

        AssertSingleProblem(problems, typeof(SalesOrderGrain).FullName!, "is registered more than once");
    }

    /// <summary>
    /// Two grains with one aggregate type are reported, naming both.
    /// </summary>
    [Fact]
    public void GivenTwoGrainsWithOneAggregateTypeWhenCheckingThenReportsIt()
    {
        var twin = SalesOrderRegistrations.Build<SalesOrderTwinGrain>(SalesOrderRegistration.Configure);

        var problems = JournalAggregateChecks.Check([SalesOrderRegistrations.Build(), twin]);

        AssertSingleProblem(
            problems,
            $"the aggregate type '{SalesOrderRegistration.AggregateType}' is used by more than one grain",
            typeof(SalesOrderTwinGrain).FullName!);
    }

    /// <summary>
    /// Snapshots registered with the grain's own state have no problem.
    /// </summary>
    [Fact]
    public void GivenSnapshotsOfTheGrainsStateWhenCheckingThenFindsNoProblem()
    {
        var registration = SalesOrderRegistrations.Build(
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 10));

        var problems = JournalAggregateChecks.Check([registration]);

        Assert.Empty(problems);
    }

    /// <summary>
    /// Snapshots registered with the <c>JsonTypeInfo</c> of another state than the grain's <c>TState</c> are
    /// reported when the silo starts, not when the grain first activates.
    /// </summary>
    [Fact]
    public void GivenSnapshotsOfAnotherStateWhenCheckingThenReportsIt()
    {
        var registration = SalesOrderRegistrations.Build(aggregate =>
        {
            SalesOrderRegistration.Configure(aggregate);
            aggregate.WithSnapshots(ContractJson.Default.PlainState, stateVersion: 1);
        });

        var problems = JournalAggregateChecks.Check([registration]);

        AssertSingleProblem(
            problems,
            $"registers snapshots of {typeof(PlainState)}, but its state is {typeof(SalesOrderState)}",
            "pass the JsonTypeInfo of SalesOrderState to WithSnapshots");
    }

    /// <summary>
    /// Problems from different checks and grains are all reported.
    /// </summary>
    [Fact]
    public void GivenProblemsInTwoGrainsWhenCheckingThenReportsAll()
    {
        var unmarked = SalesOrderRegistrations.Build<UnmarkedGrain>(SalesOrderRegistration.Configure);
        var widget = SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", Schema("created")));

        var problems = JournalAggregateChecks.Check([unmarked, widget]);

        Assert.Equal(2, problems.Count);
    }

    private static JournalAggregateRegistration CompleteWidget() =>
        SalesOrderRegistrations.Build<WidgetGrain>(aggregate => aggregate
            .WithEvent(WidgetJson.Default.WidgetCreated, "com.example.catalog.widget.created.v1", Schema("created"))
            .WithEvent(WidgetJson.Default.WidgetRenamed, "com.example.catalog.widget.renamed.v1", Schema("renamed")));

    private static string Schema(string @event) => $"https://example.com/schemas/catalog/widget/{@event}/v1.0.json";

    private static void AssertSingleProblem(IReadOnlyList<string> problems, string part, string otherPart)
    {
        var problem = Assert.Single(problems);
        Assert.Contains(part, problem, StringComparison.Ordinal);
        Assert.Contains(otherPart, problem, StringComparison.Ordinal);
    }
}
