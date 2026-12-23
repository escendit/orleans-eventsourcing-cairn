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
    /// The snapshot statements target the table of the same name in the <c>snapshots</c> schema, quoted.
    /// </summary>
    [Fact]
    public void GivenSalesOrderWhenBuildingThenTheSnapshotTableIsQuotedSnapshotsSalesOrder()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal("snapshots.\"sales_order\"", statements.SnapshotTable);
    }

    /// <summary>
    /// The read after a version selects the read columns of one aggregate past it, in version order.
    /// </summary>
    [Fact]
    public void GivenReadAfterWhenBuildingThenSelectsOneAggregatePastAVersionInVersionOrder()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            $"SELECT {string.Join(", ", JournalColumns.Read)} FROM journals.\"sales_order\" "
            + "WHERE organization = $1 AND aggregate_id = $2 AND version > $3 ORDER BY version",
            statements.ReadAfter);
    }

    /// <summary>
    /// The snapshot read looks the stream's snapshot up, and the journal row at its version, each by primary key. It
    /// tells whether the state and the event match, and returns the data only when both do.
    /// </summary>
    [Fact]
    public void GivenReadSnapshotWhenBuildingThenChecksTheStateAndTheEventAndReturnsDataOnlyWhenBothMatch()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            "SELECT snapshot.version, "
            + "snapshot.state_version = $3 AND snapshot.state_hash = $4, "
            + "coalesce(journal_event.id = snapshot.event_id, false), "
            + "CASE WHEN snapshot.state_version = $3 AND snapshot.state_hash = $4 "
            + "AND journal_event.id = snapshot.event_id THEN snapshot.data END "
            + "FROM snapshots.\"sales_order\" AS snapshot "
            + "LEFT JOIN journals.\"sales_order\" AS journal_event "
            + "ON journal_event.organization = snapshot.organization "
            + "AND journal_event.aggregate_id = snapshot.aggregate_id "
            + "AND journal_event.version = snapshot.version "
            + "WHERE snapshot.organization = $1 AND snapshot.aggregate_id = $2",
            statements.ReadSnapshot);
    }

    /// <summary>
    /// The snapshot write is ADR 0004's upsert: it copies the event's id from the journal row at the version, writes
    /// nothing without one, and replaces the stored snapshot only with a later one, or one of another state.
    /// </summary>
    [Fact]
    public void GivenUpsertSnapshotWhenBuildingThenCopiesTheEventIdAndReplacesOnlyForward()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            "INSERT INTO snapshots.\"sales_order\" AS snapshot "
            + "(organization, aggregate_id, version, event_id, state_version, state_hash, data) "
            + "SELECT journal_event.organization, journal_event.aggregate_id, journal_event.version, journal_event.id, "
            + "$4, $5, $6 "
            + "FROM journals.\"sales_order\" AS journal_event "
            + "WHERE journal_event.organization = $1 AND journal_event.aggregate_id = $2 AND journal_event.version = $3 "
            + "ON CONFLICT (organization, aggregate_id) DO UPDATE "
            + "SET version = excluded.version, event_id = excluded.event_id, state_version = excluded.state_version, "
            + "state_hash = excluded.state_hash, data = excluded.data, recorded_at = now() "
            + "WHERE excluded.state_version <> snapshot.state_version "
            + "OR excluded.state_hash <> snapshot.state_hash "
            + "OR excluded.version > snapshot.version",
            statements.UpsertSnapshot);
    }

    /// <summary>
    /// The erasure deletes one organization's snapshots, by parameter.
    /// </summary>
    [Fact]
    public void GivenDeleteSnapshotsOfOrganizationWhenBuildingThenDeletesByOrganizationParameter()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            "DELETE FROM snapshots.\"sales_order\" WHERE organization = $1",
            statements.DeleteSnapshotsOfOrganization);
    }

    /// <summary>
    /// The snapshot probe selects every column of the snapshot table the store reads or writes, and no rows.
    /// </summary>
    [Fact]
    public void GivenSnapshotProbeWhenBuildingThenSelectsEverySnapshotColumnWithoutRows()
    {
        var statements = JournalTableStatements.For("sales.order");

        Assert.Equal(
            "SELECT organization, aggregate_id, version, event_id, state_version, state_hash, data, recorded_at "
            + "FROM snapshots.\"sales_order\" LIMIT 0",
            statements.SnapshotProbe);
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
