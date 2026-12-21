// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Journal;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Journal;
using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests what <c>Create.JournalTable</c> and <c>Delete.JournalTable</c> add to a migration, without a database. The
/// integration tests run them on PostgreSQL.
/// </summary>
public class JournalTableExpressionRootExtensionsTests
{
    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected before anything is added to the migration.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [InlineData("Sales.Order")]
    [InlineData("sales-order")]
    [InlineData("sales.order\"; DROP SCHEMA journal; --")]
    public void GivenInvalidAggregateTypeWhenCreatingAJournalTableThenThrowsAndAddsNothing(string aggregateType)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new CreateExpressionRoot(context).JournalTable(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected by <c>Delete.JournalTable</c> too.
    /// </summary>
    [Fact]
    public void GivenInvalidAggregateTypeWhenDeletingAJournalTableThenThrowsAndAddsNothing()
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new DeleteExpressionRoot(context).JournalTable("Sales.Order"));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// A role that can't be an identifier is rejected before anything is added to the migration.
    /// </summary>
    /// <param name="role">The role.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("journal\0writer")]
    public void GivenInvalidRoleWhenCreatingAJournalTableThenThrowsAndAddsNothing(string role)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(
            () => new CreateExpressionRoot(context).JournalTable("sales.order", role));

        Assert.Equal("role", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// The role is quoted in every grant, so it can't change the statement.
    /// </summary>
    [Fact]
    public void GivenRoleWhenCreatingAJournalTableThenGrantsToTheQuotedRole()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order", "journal \"writer\"");

        var grants = Assert.Single(Sql(context), sql => sql.Contains("GRANT", StringComparison.Ordinal));
        Assert.Equal(
            """"
            GRANT SELECT, INSERT ON TABLE journal."sales_order" TO "journal ""writer""";
            GRANT USAGE ON SCHEMA journal TO "journal ""writer""";
            GRANT USAGE ON SEQUENCE journal.position TO "journal ""writer""";
            GRANT SELECT ON TABLE journal.aggregates TO "journal ""writer""";
            """",
            grants);
    }

    /// <summary>
    /// With no role, nothing is granted.
    /// </summary>
    [Fact]
    public void GivenNoRoleWhenCreatingAJournalTableThenGrantsNothing()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        Assert.NotEmpty(context.Expressions);
        Assert.DoesNotContain(Sql(context), sql => sql.Contains("GRANT", StringComparison.Ordinal));
    }

    /// <summary>
    /// The table is recorded in the catalog under its aggregate type.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingAJournalTableThenRecordsItInTheCatalog()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).JournalTable("sales.order");

        var insert = Assert.Single(context.Expressions.OfType<InsertDataExpression>());
        Assert.Equal("journal", insert.SchemaName);
        Assert.Equal("aggregates", insert.TableName);
        var row = Assert.Single(insert.Rows);
        Assert.Equal(
            [new("aggregate_type", "sales.order"), new("table_name", "sales_order")],
            row);
    }

    private static MigrationContext CreateContext() =>
        new(querySchema: null!, new ServiceCollection().BuildServiceProvider(), connection: null);

    private static IEnumerable<string> Sql(IMigrationContext context) =>
        context.Expressions.OfType<ExecuteSqlStatementExpression>().Select(expression => expression.SqlStatement);
}
