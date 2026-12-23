// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL.Journal;

extern alias store;

using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Xunit;

/// <summary>
/// Tests the SQL built for a journal table.
/// </summary>
public class JournalTableStatementsTests
{
    /// <summary>
    /// Gets aggregate types whose table name breaks the rules.
    /// </summary>
    /// <value>The aggregate types.</value>
    public static TheoryData<string> InvalidAggregateTypes { get; } =
    [
        string.Empty,
        "Sales.Order",
        "sales-order",
        "sales.order\"; DROP TABLE journals.aggregates; --",
        "aggregates",
        "position",
        new string('a', 50),
    ];

    /// <summary>
    /// The statements target the derived table in the <c>journals</c> schema, quoted.
    /// </summary>
    [Fact]
    public void GivenSalesOrderWhenBuildingThenTargetsQuotedJournalSalesOrder()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal("sales_order", statements.TableName);
        Assert.Equal("sales_order_pkey", statements.PrimaryKey);
        Assert.StartsWith("INSERT INTO journals.\"sales_order\" (", statements.Insert, StringComparison.Ordinal);
        Assert.Contains("FROM journals.\"sales_order\"", statements.Read, StringComparison.Ordinal);
        Assert.StartsWith("DELETE FROM journals.\"sales_order\"", statements.DeleteOrganization, StringComparison.Ordinal);
    }

    /// <summary>
    /// The insert names every written column once, with one positional parameter each, in order, and inserts only
    /// when the event is the stream's first or follows the previous version, so an append to a stream that isn't at
    /// the expected version inserts nothing.
    /// </summary>
    [Fact]
    public void GivenInsertWhenBuildingThenInsertsOnlyAfterThePreviousVersion()
    {
        var statements = JournalTableStatements.For("sales.order");
        var columns = string.Join(", ", JournalColumns.Written);
        var parameters = string.Join(", ", Enumerable.Range(1, JournalColumns.Written.Count).Select(i => $"${i}"));

        Assert.Equal(
            $"INSERT INTO journals.\"sales_order\" ({columns}) SELECT {parameters} "
            + "WHERE $3 = 1 OR EXISTS (SELECT 1 FROM journals.\"sales_order\" "
            + "WHERE organization = $1 AND aggregate_id = $2 AND version = $3 - 1)",
            statements.Insert);
    }

    /// <summary>
    /// The read selects the read columns for one organization and aggregate id, in version order.
    /// </summary>
    [Fact]
    public void GivenReadWhenBuildingThenSelectsOneAggregateInVersionOrder()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            $"SELECT {string.Join(", ", JournalColumns.Read)} FROM journals.\"sales_order\" "
            + "WHERE organization = $1 AND aggregate_id = $2 ORDER BY version",
            statements.Read);
    }

    /// <summary>
    /// The erasure deletes one organization's rows, by parameter.
    /// </summary>
    [Fact]
    public void GivenDeleteOrganizationWhenBuildingThenDeletesByOrganizationParameter()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal("DELETE FROM journals.\"sales_order\" WHERE organization = $1", statements.DeleteOrganization);
    }

    /// <summary>
    /// The probe selects every column the store writes or reads, each once, and no rows, so it fails on a missing
    /// column or a missing <c>SELECT</c> without reading the journal.
    /// </summary>
    [Fact]
    public void GivenProbeWhenBuildingThenSelectsEveryColumnTheStoreUsesWithoutRows()
    {
        var statements = JournalTableStatements.For("sales.order");
        string[] columns =
        [
            "organization", "aggregate_id", "version", "id", "source", "type", "datacontenttype", "dataschema",
            "partitionkey", "data", "dataref", "correlationid", "causationid", "traceparent", "tracestate", "authtype",
            "authid", "occurred_at", "raised_at", "recorded_at",
        ];

        Assert.Equal(
            $"SELECT {string.Join(", ", columns)} FROM journals.\"sales_order\" LIMIT 0",
            statements.Probe);
    }

    /// <summary>
    /// The store writes every column but <c>position</c> and <c>recorded_at</c>, which come from the database, and
    /// reads every column but <c>position</c>, which is never exposed, and the stream's own columns.
    /// </summary>
    [Fact]
    public void GivenColumnsWhenListingThenLeaveDatabaseAndStreamColumnsOut()
    {
        string[] stored =
        [
            "id", "source", "type", "datacontenttype", "dataschema", "partitionkey", "data", "dataref",
            "correlationid", "causationid", "traceparent", "tracestate", "authtype", "authid", "occurred_at",
            "raised_at",
        ];

        Assert.Equal(["organization", "aggregate_id", "version", .. stored], JournalColumns.Written);
        Assert.Equal(["version", .. stored, "recorded_at"], JournalColumns.Read);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected before any SQL is built.
    /// </summary>
    /// <param name="invalid">The aggregate type.</param>
    [Theory]
    [MemberData(nameof(InvalidAggregateTypes))]
    public void GivenInvalidAggregateTypeWhenBuildingThenThrowsArgumentException(string invalid) =>
        Assert.Throws<ArgumentException>("aggregateType", () => JournalTableStatements.For(invalid));

    /// <summary>
    /// The cache builds an aggregate type's statements once.
    /// </summary>
    [Fact]
    public void GivenSameAggregateTypeTwiceWhenGettingThenReturnsCachedInstance()
    {
        var cache = new JournalStatementCache();

        var first = cache.Get("sales.order");
        var second = cache.Get("sales.order");

        Assert.Same(first, second);
        Assert.NotSame(first, cache.Get("sales.invoice"));
    }
}
