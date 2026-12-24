// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;
using Xunit;

/// <summary>
/// Tests the transaction horizon's SQL: one statement per batch, below the horizon, in
/// <c>(transaction_id, position)</c> order, on the quoted table derived from the aggregate type.
/// </summary>
public class TransactionHorizonStatementsTests
{
    /// <summary>
    /// The read is the statement of ADR 0007, on the derived table, with every value a parameter.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenBuildingTheReadThenReadsBelowTheHorizonInOrder()
    {
        var read = TransactionHorizonStatements.For("sales.order").Read;

        Assert.Contains("FROM journals.\"sales_order\" ", read, StringComparison.Ordinal);
        Assert.EndsWith(
            "WHERE (transaction_id, position) > ($1, $2) "
            + "AND transaction_id < pg_snapshot_xmin(pg_current_snapshot()) "
            + "ORDER BY transaction_id, position LIMIT $3",
            read,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules has no statements.
    /// </summary>
    [Fact]
    public void GivenInvalidAggregateTypeWhenBuildingTheStatementsThenThrows()
    {
        Assert.Throws<ArgumentException>(() => TransactionHorizonStatements.For("Sales.Order"));
    }

    /// <summary>
    /// The checkpoint moves only forward: an older position doesn't overwrite a newer one.
    /// </summary>
    [Fact]
    public void GivenCheckpointWhenSavingItThenOnlyMovesForward()
    {
        Assert.Contains(
            "WHERE (excluded.transaction_id, excluded.position) > (checkpoint.transaction_id, checkpoint.position)",
            TransactionHorizonStatements.SaveCheckpoint,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The startup checks' probe selects every column a read uses from the aggregate type's table, and no row; the
    /// index they check is the table's <c>_relay_idx</c>.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenBuildingTheProbeThenSelectsTheReadsColumnsAndNoRow()
    {
        var statements = TransactionHorizonStatements.For("sales.order");

        var columns = statements.Read[..statements.Read.IndexOf(" FROM ", StringComparison.Ordinal)];
        Assert.Equal($"{columns} FROM journals.\"sales_order\" WHERE false", statements.Probe);
        Assert.Equal("sales_order", statements.TableName);
        Assert.Equal("sales_order_relay_idx", statements.IndexName);
    }

    /// <summary>
    /// The held event's age reads only the committed rows at or above the horizon, which the relay hasn't read yet,
    /// from the aggregate type's table, and is 0 when there are none.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenBuildingTheHeldEventAgeThenReadsAtOrAboveTheHorizon()
    {
        var statement = TransactionHorizonStatements.For("sales.order").HeldEventAge;

        Assert.StartsWith("SELECT coalesce(extract(epoch FROM now() - min(recorded_at)), 0)::float8 ", statement, StringComparison.Ordinal);
        Assert.Contains("FROM journals.\"sales_order\" ", statement, StringComparison.Ordinal);
        Assert.EndsWith("WHERE transaction_id >= pg_snapshot_xmin(pg_current_snapshot())", statement, StringComparison.Ordinal);
    }
}
