// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Upcasting;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Upcasting;
using Xunit;

/// <summary>
/// Tests <see cref="UpcasterPath"/>: where each upcaster leads, and the stored type of its source. The paths only
/// follow CLR types, so the tests chain the <c>sales.order</c> types in whatever order they need.
/// </summary>
public class UpcasterPathTests
{
    private const string PlacedV3 = "com.example.sales.order.placed.v3";

    /// <summary>
    /// One step to a current event: the source is stored one major lower.
    /// </summary>
    [Fact]
    public void GivenOneStepToAV2EventWhenResolvingThenTheSourceIsStoredAsV1()
    {
        var registration = SalesOrderRegistrations.Build();

        var path = Assert.Single(UpcasterPath.Resolve(registration));

        Assert.Null(path.Problem);
        Assert.Equal(new EventTypeName("com.example.sales.order.placed", 1), path.StoredType);
        Assert.Equal(typeof(OrderPlaced), path.Target?.ClrType);
    }

    /// <summary>
    /// Two steps to a v3 event: the first source is stored as v1, the second as v2, and the first path holds both
    /// steps in order.
    /// </summary>
    [Fact]
    public void GivenTwoStepsToAV3EventWhenResolvingThenEachSourceIsStoredOneMajorLowerPerStep()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedV3, SalesOrderRegistration.PlacedSchema)
            .WithUpcaster<OrderPlacedV1, OrderLineAdded>(SalesOrderJson.Default.OrderPlacedV1, _ => new OrderLineAdded("x", 1))
            .WithUpcaster<OrderLineAdded, OrderPlaced>(SalesOrderJson.Default.OrderLineAdded, _ => new OrderPlaced(1m, "EUR")));

        var paths = UpcasterPath.Resolve(registration);

        Assert.Collection(
            paths,
            path =>
            {
                Assert.Equal(new EventTypeName("com.example.sales.order.placed", 1), path.StoredType);
                Assert.Equal([typeof(OrderPlacedV1), typeof(OrderLineAdded)], path.Steps.Select(step => step.From));
            },
            path => Assert.Equal(new EventTypeName("com.example.sales.order.placed", 2), path.StoredType));
    }

    /// <summary>
    /// An upcaster whose target is neither an event nor another upcaster's source leads nowhere.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterToAnUnregisteredTypeWhenResolvingThenReportsWhereItLeads()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2));

        var path = Assert.Single(UpcasterPath.Resolve(registration));

        Assert.Null(path.StoredType);
        Assert.Contains("neither registered as an event nor upcast further", path.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// Upcasters that lead back to their own source are a cycle.
    /// </summary>
    [Fact]
    public void GivenUpcastersThatLeadBackToTheirSourceWhenResolvingThenReportsACycle()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithUpcaster<OrderPlacedV1, OrderLineAdded>(SalesOrderJson.Default.OrderPlacedV1, _ => new OrderLineAdded("x", 1))
            .WithUpcaster<OrderLineAdded, OrderPlacedV1>(SalesOrderJson.Default.OrderLineAdded, _ => new OrderPlacedV1(1m)));

        var paths = UpcasterPath.Resolve(registration);

        Assert.All(paths, path => Assert.Contains("a cycle", path.Problem, StringComparison.Ordinal));
    }

    /// <summary>
    /// More steps than the target's major would store the source below v1.
    /// </summary>
    [Fact]
    public void GivenMoreStepsThanTheTargetsMajorWhenResolvingThenReportsBelowV1()
    {
        var registration = SalesOrderRegistrations.Build(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, SalesOrderRegistration.LineAddedType, SalesOrderRegistration.LineAddedSchema)
            .WithUpcaster<OrderPlacedV1, OrderLineAdded>(SalesOrderJson.Default.OrderPlacedV1, _ => new OrderLineAdded("x", 1)));

        var path = Assert.Single(UpcasterPath.Resolve(registration));

        Assert.Null(path.StoredType);
        Assert.Contains("below v1", path.Problem, StringComparison.Ordinal);
    }
}
