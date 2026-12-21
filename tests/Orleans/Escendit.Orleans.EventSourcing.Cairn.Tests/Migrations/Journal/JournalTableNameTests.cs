// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using Xunit;

/// <summary>
/// Tests how a journal table name is derived from an aggregate type, and which aggregate types are rejected.
/// </summary>
public class JournalTableNameTests
{
    /// <summary>
    /// Gets aggregate types whose table name breaks the rules: not <c>^[a-z][a-z0-9_]*$</c> after <c>.</c> becomes
    /// <c>_</c>.
    /// </summary>
    /// <value>The rejected aggregate types.</value>
    public static TheoryData<string> RejectedAggregateTypes { get; } = new()
    {
        string.Empty,
        "Sales.Order",
        "sales.Order",
        "1sales.order",
        "_sales.order",
        ".sales.order",
        "sales-order",
        "sales order",
        " sales.order",
        "sales.order ",
        "sales/order",
        "sales\"order",
        "sales.ord\u00e9r",
        "sales.order\0",
        "sales.order\n",
    };

    /// <summary>
    /// A dot in the aggregate type becomes an underscore in the table name.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="expected">The expected table name.</param>
    [Theory]
    [InlineData("sales.order", "sales_order")]
    [InlineData("order", "order")]
    [InlineData("sales.order.v2", "sales_order_v2")]
    [InlineData("sales_order", "sales_order")]
    [InlineData("a", "a")]
    public void GivenValidAggregateTypeWhenDerivingTheTableNameThenDotsBecomeUnderscores(
        string aggregateType,
        string expected)
    {
        var tableName = JournalTableName.FromAggregateType(aggregateType);

        Assert.Equal(expected, tableName);
    }

    /// <summary>
    /// An aggregate type whose table name doesn't match <c>^[a-z][a-z0-9_]*$</c> is rejected.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [MemberData(nameof(RejectedAggregateTypes))]
    public void GivenInvalidAggregateTypeWhenDerivingTheTableNameThenThrowsArgumentException(string aggregateType)
    {
        var exception = Assert.Throws<ArgumentException>(() => JournalTableName.FromAggregateType(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
    }

    /// <summary>
    /// A null aggregate type is rejected.
    /// </summary>
    [Fact]
    public void GivenNullAggregateTypeWhenDerivingTheTableNameThenThrowsArgumentNullException()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => JournalTableName.FromAggregateType(null!));

        Assert.Equal("aggregateType", exception.ParamName);
    }

    /// <summary>
    /// A table name of exactly 63 bytes, PostgreSQL's identifier limit, is accepted.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeOf63BytesWhenDerivingTheTableNameThenIsAccepted()
    {
        var aggregateType = "sales." + new string('o', 57);

        var tableName = JournalTableName.FromAggregateType(aggregateType);

        Assert.Equal("sales_" + new string('o', 57), tableName);
        Assert.Equal(63, tableName.Length);
    }

    /// <summary>
    /// A table name of 64 bytes would be truncated by PostgreSQL, so it's rejected.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeOf64BytesWhenDerivingTheTableNameThenThrowsArgumentException()
    {
        var aggregateType = "sales." + new string('o', 58);

        var exception = Assert.Throws<ArgumentException>(() => JournalTableName.FromAggregateType(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Contains("63", exception.Message, StringComparison.Ordinal);
    }
}
