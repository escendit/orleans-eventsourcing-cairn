// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;
using Xunit;

/// <summary>
/// Tests which catalogued aggregate types the transaction horizon reads, without a database. The integration tests
/// read a real catalog.
/// </summary>
public class TransactionHorizonStrategyTests
{
    private static readonly Dictionary<string, CataloguedTable> Catalog = new(StringComparer.Ordinal)
    {
        ["sales.invoice"] = new("sales_invoice", Exists: true, HasRelaySchema: false),
        ["sales.order"] = new("sales_order", Exists: true, HasRelaySchema: true),
        ["sales.refund"] = new("sales_refund", Exists: false, HasRelaySchema: false),
        ["sales.return"] = new("other_table", Exists: true, HasRelaySchema: true),
    };

    /// <summary>
    /// With no aggregate type listed, the relay reads every one opted in with the derived table, and one whose table
    /// is gone, which the startup checks report; never one whose table hasn't the relay's column.
    /// </summary>
    [Fact]
    public void GivenNoListedTypesWhenSelectingThenReadsEveryOptedInType()
    {
        var selected = TransactionHorizonStrategy.Select(Catalog, new TransactionHorizonOptions());

        Assert.Equal(["sales.order", "sales.refund"], selected);
    }

    /// <summary>
    /// A listed aggregate type whose table hasn't the relay's column isn't read either.
    /// </summary>
    [Fact]
    public void GivenListedTypeWithoutTheRelayColumnWhenSelectingThenLeavesItOut()
    {
        var options = new TransactionHorizonOptions { AggregateTypes = ["sales.invoice", "sales.order"] };

        var selected = TransactionHorizonStrategy.Select(Catalog, options);

        Assert.Equal(["sales.order"], selected);
    }
}
