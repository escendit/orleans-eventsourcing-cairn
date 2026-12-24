// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Xunit;

/// <summary>
/// Tests how a journal table name is derived from an aggregate type, and which aggregate types are rejected.
/// </summary>
public class JournalTableNameTests
{
    /// <summary>
    /// Gets aggregate types whose table name breaks the rules: not <c>^[a-z][a-z0-9_]*$</c> after <c>.</c> becomes
    /// <c>_</c>, or the name of an object every journal table shares.
    /// </summary>
    /// <value>The rejected aggregate types.</value>
    public static TheoryData<string> RejectedAggregateTypes { get; } =
    [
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
        "aggregates",
        "position",
        "schema.version",
        "schema_version",
    ];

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
    /// A table name of 49 bytes is accepted: its longest constraint name, <c>&lt;table&gt;_version_check</c>, is then
    /// exactly 63 bytes, PostgreSQL's identifier limit.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeOf49BytesWhenDerivingTheTableNameThenIsAccepted()
    {
        var aggregateType = "sales." + new string('o', 43);

        var tableName = JournalTableName.FromAggregateType(aggregateType);

        Assert.Equal("sales_" + new string('o', 43), tableName);
        Assert.Equal(49, tableName.Length);
        Assert.Equal(63, JournalTableName.VersionCheck(tableName).Length);
    }

    /// <summary>
    /// A table name of 50 bytes is rejected: PostgreSQL would truncate its constraint names.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeOf50BytesWhenDerivingTheTableNameThenThrowsArgumentException()
    {
        var aggregateType = "sales." + new string('o', 44);

        var exception = Assert.Throws<ArgumentException>(() => JournalTableName.FromAggregateType(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Contains("49", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The constraint names follow PostgreSQL's own convention.
    /// </summary>
    [Fact]
    public void GivenTableNameWhenNamingTheConstraintsThenFollowsPostgreSqlsConvention()
    {
        Assert.Equal("sales_order_pkey", JournalTableName.PrimaryKey("sales_order"));
        Assert.Equal("sales_order_id_key", JournalTableName.IdUniqueKey("sales_order"));
        Assert.Equal("sales_order_version_check", JournalTableName.VersionCheck("sales_order"));
    }

    /// <summary>
    /// The relay's index is <c>&lt;table&gt;_relay_idx</c>, which fits PostgreSQL's 63-byte limit after the longest
    /// table name.
    /// </summary>
    [Fact]
    public void GivenTableNameWhenNamingTheRelayIndexThenItFitsTheLimit()
    {
        var longest = new string('t', JournalTableName.MaxBytes);

        Assert.Equal("sales_order_relay_idx", JournalTableName.RelayIndex("sales_order"));
        Assert.True(JournalTableName.RelayIndex(longest).Length <= PostgreSqlIdentifier.MaxBytes);
    }
}
