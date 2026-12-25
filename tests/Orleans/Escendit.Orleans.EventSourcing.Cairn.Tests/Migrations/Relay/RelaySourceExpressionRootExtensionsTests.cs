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
/// Tests the arguments <c>Create.RelaySource</c> and <c>Delete.RelaySource</c> accept, and the expressions they add,
/// without a database. The integration tests run them on PostgreSQL.
/// </summary>
public class RelaySourceExpressionRootExtensionsTests
{
    /// <summary>
    /// Gets aggregate types whose table name breaks the rules, including the shared catalog's.
    /// </summary>
    /// <value>The rejected aggregate types.</value>
    public static TheoryData<string> InvalidAggregateTypes { get; } =
        ["Sales.Order", "sales-order", "aggregates", "sales.order\"; DROP SCHEMA journals; --"];

    /// <summary>
    /// Gets lock timeouts that are rejected: none, negative, not whole milliseconds, or more than PostgreSQL's
    /// <c>lock_timeout</c> holds.
    /// </summary>
    /// <value>The rejected lock timeouts.</value>
    public static TheoryData<TimeSpan> InvalidLockTimeouts { get; } =
    [
        TimeSpan.Zero,
        TimeSpan.FromMilliseconds(-1),
        TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond + 1),
        TimeSpan.FromMilliseconds(int.MaxValue + 1L),
    ];

    /// <summary>
    /// Opting a rejected aggregate type in throws before adding an expression.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [MemberData(nameof(InvalidAggregateTypes))]
    public void GivenInvalidAggregateTypeWhenCreatingARelaySourceThenThrowsAndAddsNothing(string aggregateType)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            new CreateExpressionRoot(context).RelaySource(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Opting a rejected aggregate type out throws before adding an expression.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [MemberData(nameof(InvalidAggregateTypes))]
    public void GivenInvalidAggregateTypeWhenDeletingARelaySourceThenThrowsAndAddsNothing(string aggregateType)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentException>(() =>
            new DeleteExpressionRoot(context).RelaySource(aggregateType));

        Assert.Equal("aggregateType", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Opting in with a rejected lock timeout throws before adding an expression.
    /// </summary>
    /// <param name="lockTimeout">The lock timeout.</param>
    [Theory]
    [MemberData(nameof(InvalidLockTimeouts))]
    public void GivenInvalidLockTimeoutWhenCreatingARelaySourceThenThrowsAndAddsNothing(TimeSpan lockTimeout)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new CreateExpressionRoot(context).RelaySource("sales.order", lockTimeout));

        Assert.Equal("lockTimeout", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Opting out with a rejected lock timeout throws before adding an expression.
    /// </summary>
    /// <param name="lockTimeout">The lock timeout.</param>
    [Theory]
    [MemberData(nameof(InvalidLockTimeouts))]
    public void GivenInvalidLockTimeoutWhenDeletingARelaySourceThenThrowsAndAddsNothing(TimeSpan lockTimeout)
    {
        var context = CreateContext();

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new DeleteExpressionRoot(context).RelaySource("sales.order", lockTimeout));

        Assert.Equal("lockTimeout", exception.ParamName);
        Assert.Empty(context.Expressions);
    }

    /// <summary>
    /// Opting an aggregate type in adds one operation, which decides when the migration runs whether it can build the
    /// index concurrently, outside a transaction.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenCreatingARelaySourceThenAddsOneOperation()
    {
        var context = CreateContext();

        new CreateExpressionRoot(context).RelaySource("sales.order");

        var operation = Assert.IsType<PerformDBOperationExpression>(Assert.Single(context.Expressions));
        Assert.Contains("sales.order", operation.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// Opting an aggregate type out adds one operation.
    /// </summary>
    [Fact]
    public void GivenAggregateTypeWhenDeletingARelaySourceThenAddsOneOperation()
    {
        var context = CreateContext();

        new DeleteExpressionRoot(context).RelaySource("sales.order", TimeSpan.FromMilliseconds(int.MaxValue));

        var operation = Assert.IsType<PerformDBOperationExpression>(Assert.Single(context.Expressions));
        Assert.Contains("sales.order", operation.Description, StringComparison.Ordinal);
    }

    private static MigrationContext CreateContext() =>
        new(querySchema: null!, new ServiceCollection().BuildServiceProvider(), connection: null);
}
