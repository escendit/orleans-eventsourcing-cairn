// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations.Relay;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Relay;
using FluentMigrator.Builders.Create;
using FluentMigrator.Builders.Delete;
using FluentMigrator.Expressions;
using FluentMigrator.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests the arguments <c>Create.RelayAccess</c> and <c>Delete.RelayAccess</c> accept, and the expressions they add.
/// </summary>
public class RelayAccessExpressionRootExtensionsTests
{
    /// <summary>
    /// Gets roles that are rejected: <c>public</c>, which PostgreSQL reads as every role, and names that aren't
    /// identifiers.
    /// </summary>
    /// <value>The rejected roles.</value>
    public static TheoryData<string> InvalidRoles { get; } = ["public", string.Empty, " ", "relay\0role", new string('r', 64)];

    /// <summary>
    /// Granting every catalogued type to a rejected role throws before adding an expression.
    /// </summary>
    /// <param name="role">The role.</param>
    [Theory]
    [MemberData(nameof(InvalidRoles))]
    public void GivenInvalidRoleWhenGrantingTheRelayThenThrowsAndAddsNothing(string role)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() => new CreateExpressionRoot(context).RelayAccess(role));

        Assert.Equal("role", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Granting listed types to a rejected role throws before adding an expression.
    /// </summary>
    /// <param name="role">The role.</param>
    [Theory]
    [MemberData(nameof(InvalidRoles))]
    public void GivenInvalidRoleWhenGrantingTheRelayListedTypesThenThrowsAndAddsNothing(string role)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            new CreateExpressionRoot(context).RelayAccess(role, "sales.order"));

        Assert.Equal("role", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Revoking from a rejected role throws before adding an expression.
    /// </summary>
    /// <param name="role">The role.</param>
    [Theory]
    [MemberData(nameof(InvalidRoles))]
    public void GivenInvalidRoleWhenRevokingTheRelayThenThrowsAndAddsNothing(string role)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() => new DeleteExpressionRoot(context).RelayAccess(role));

        Assert.Equal("role", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// An empty list of aggregate types is rejected: <c>RelayAccess(role)</c> grants every catalogued type.
    /// </summary>
    [Fact]
    public void GivenNoAggregateTypesWhenGrantingTheRelayListedTypesThenThrows()
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            new CreateExpressionRoot(context).RelayAccess("journal_relay", []));

        Assert.Equal("aggregateTypes", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected.
    /// </summary>
    [Fact]
    public void GivenInvalidAggregateTypeWhenGrantingTheRelayListedTypesThenThrows()
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            new CreateExpressionRoot(context).RelayAccess("journal_relay", "sales.order", "Sales.Invoice"));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Granting listed types checks the <c>relays</c> schema and the catalog first, then grants what the relay needs
    /// besides, then each table once, quoted, even when it's listed twice.
    /// </summary>
    [Fact]
    public void GivenListedTypesWhenGrantingTheRelayThenChecksFirstAndGrantsEachTableOnce()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).RelayAccess("journal_relay", "sales.order", "sales.invoice", "sales.order");

        Assert.Collection(
            context.Expressions,
            expression => Assert.IsType<PerformDBOperationExpression>(expression),
            expression => Assert.IsType<PerformDBOperationExpression>(expression),
            expression => Assert.Contains(
                "GRANT SELECT, INSERT, UPDATE ON TABLE relays.checkpoints TO \"journal_relay\";",
                Assert.IsType<ExecuteSqlStatementExpression>(expression).SqlStatement,
                StringComparison.Ordinal),
            expression => Assert.Equal(
                "GRANT SELECT ON TABLE journals.\"sales_order\" TO \"journal_relay\";",
                Assert.IsType<ExecuteSqlStatementExpression>(expression).SqlStatement),
            expression => Assert.Equal(
                "GRANT SELECT ON TABLE journals.\"sales_invoice\" TO \"journal_relay\";",
                Assert.IsType<ExecuteSqlStatementExpression>(expression).SqlStatement));
    }

    /// <summary>
    /// Granting every catalogued type loops over the catalog in one block, with the role as a quoted literal that
    /// <c>format('%I')</c> quotes as an identifier.
    /// </summary>
    [Fact]
    public void GivenRoleWithQuotesWhenGrantingTheRelayThenPassesItToTheLoopAsALiteral()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).RelayAccess("relay'role");

        var loop = Assert.Single(
            context.Expressions.OfType<ExecuteSqlStatementExpression>(),
            expression => expression.SqlStatement.StartsWith("DO ", StringComparison.Ordinal));
        Assert.Contains(
            "EXECUTE format(''GRANT SELECT ON TABLE journals.%I TO %I'', journal_table, ''relay''''role'')",
            loop.SqlStatement,
            StringComparison.Ordinal);
    }

    private static MigrationContext CreateContext() =>
        new(querySchema: null!, new ServiceCollection().BuildServiceProvider(), connection: null);
}
