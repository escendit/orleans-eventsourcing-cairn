// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Folds every committed <c>sales.order</c> fixture, per aggregate, through the registry's upcasters and
/// <see cref="SalesOrderState.Apply"/>.
/// </summary>
public class SalesOrderStateTests
{
    /// <summary>
    /// Every fixture folds without error, and each aggregate ends in the state its events describe.
    /// </summary>
    [Fact]
    public void GivenEveryFixtureWhenFoldingPerAggregateThenEachStateMatchesItsEvents()
    {
        var registry = SalesOrderRegistrations.Registry();
        var fixtures = EventFixture.LoadAll(SalesOrderRegistration.AggregateType);

        var states = fixtures
            .GroupBy(fixture => fixture.Stream.AggregateId, StringComparer.Ordinal)
            .ToDictionary(
                stream => stream.Key,
                stream => stream.Aggregate(new SalesOrderState(), (state, fixture) =>
                {
                    var @event = registry.Deserialize(fixture.Recorded.Event.Type, fixture.Recorded.Event.Data);
                    state.Apply(Assert.IsType<SalesOrderEvent>(@event, exactMatch: false));
                    return state;
                }),
                StringComparer.Ordinal);

        Assert.Equal(["order-0001", "order-0002", "order-0003"], states.Keys.Order(StringComparer.Ordinal));
        AssertState(states["order-0001"], 120.50m, SalesOrderUpcasters.DefaultCurrency, null, 3);
        AssertState(states["order-0002"], 80.00m, "CHF", null, 0);
        AssertState(states["order-0003"], 42.10m, "USD", "po-0007", 0);
    }

    private static void AssertState(SalesOrderState state, decimal amount, string currency, string? reference, int quantity)
    {
        Assert.True(state.Placed);
        Assert.Equal((amount, currency, reference, quantity), (state.Amount, state.Currency, state.Reference, state.Quantity));
    }
}
