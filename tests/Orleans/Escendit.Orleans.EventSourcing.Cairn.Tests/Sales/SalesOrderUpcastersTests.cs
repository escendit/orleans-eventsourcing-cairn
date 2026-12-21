// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fixtures;
using Xunit;

/// <summary>
/// Reads every committed <c>sales.order</c> fixture through the registry, so each upcaster runs from its old
/// fixture, and each older minor reads into the current type.
/// </summary>
public class SalesOrderUpcastersTests
{
    /// <summary>
    /// Gets every fixture's file name, with the current-shape event it must read as.
    /// </summary>
    /// <value>The fixtures and their events.</value>
    public static TheoryData<string, SalesOrderEvent> Fixtures { get; } = new()
    {
        { "com.example.sales.order.placed.v1.0.json", new OrderPlaced(120.50m, SalesOrderUpcasters.DefaultCurrency) },
        { "com.example.sales.order.placed.v2.0.json", new OrderPlaced(80.00m, "CHF") },
        { "com.example.sales.order.placed.v2.1.json", new OrderPlaced(42.10m, "USD", "po-0007") },
        { "com.example.sales.order.line-added.v1.0.json", new OrderLineAdded("sku-001", 3) },
    };

    /// <summary>
    /// Every fixture reads as its expected current-shape event: v1 through the upcaster, v2.0 with no reference.
    /// </summary>
    /// <param name="fileName">The fixture.</param>
    /// <param name="expected">The event it reads as.</param>
    [Theory]
    [MemberData(nameof(Fixtures))]
    public void GivenAStoredFixtureWhenReadingThenReturnsItsCurrentShape(string fileName, SalesOrderEvent expected)
    {
        var fixture = EventFixture.Load(SalesOrderRegistration.AggregateType, fileName);
        var registry = SalesOrderRegistrations.Registry();

        var read = registry.Deserialize(fixture.Recorded.Event.Type, fixture.Recorded.Event.Data);

        Assert.Equal(expected, read);
    }

    /// <summary>
    /// The v1 fixture upcasts to v2 with the default currency, the only thing v2 added.
    /// </summary>
    [Fact]
    public void GivenV1FixtureWhenUpcastingThenReturnsV2WithDefaultCurrency()
    {
        var fixture = EventFixture.Load(SalesOrderRegistration.AggregateType, "com.example.sales.order.placed.v1.0.json");
        var registry = SalesOrderRegistrations.Registry();

        var read = Assert.IsType<OrderPlaced>(registry.Deserialize(fixture.Recorded.Event.Type, fixture.Recorded.Event.Data));

        Assert.Equal(SalesOrderUpcasters.DefaultCurrency, read.Currency);
    }

    /// <summary>
    /// Every fixture in the folder is covered by <see cref="Fixtures"/>, so a new fixture can't go unread.
    /// </summary>
    [Fact]
    public void GivenTheFixtureFolderWhenListingThenEveryFixtureHasAnExpectedEvent()
    {
        var fixtures = EventFixture.LoadAll(SalesOrderRegistration.AggregateType);

        Assert.Equal(
            Fixtures.Select(row => row.Data.Item1).Order(StringComparer.Ordinal),
            fixtures.Select(fixture => fixture.FileName).Order(StringComparer.Ordinal));
    }
}
