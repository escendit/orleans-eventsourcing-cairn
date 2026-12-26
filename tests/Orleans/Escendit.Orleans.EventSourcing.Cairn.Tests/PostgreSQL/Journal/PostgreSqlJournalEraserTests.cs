// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL.Journal;

extern alias store;

using Npgsql;
using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Xunit;

/// <summary>
/// Tests the argument checks of erasing an organization by aggregate type. They run before a connection is opened,
/// and the data source points at a server that doesn't exist, so these tests need no database: an argument that got
/// past the checks would fail to connect instead.
/// </summary>
public class PostgreSqlJournalEraserTests
{
    // Port 1 on the local host: nothing listens there, so a connection attempt fails at once.
    private const string ConnectionString = "Host=localhost;Port=1;Database=journal;Timeout=1";

    /// <summary>
    /// Gets aggregate types whose table name breaks the rules.
    /// </summary>
    /// <value>The aggregate types.</value>
    public static TheoryData<string> InvalidAggregateTypes { get; } =
    [
        "Sales.Order",
        "sales-order",
        "sales.order\"; DROP TABLE journals.aggregates; --",
        "aggregates",
        new string('a', 50),
        "sales.order\0",
        "sales.\u00f6rder",
        " sales.order",
    ];

    /// <summary>
    /// A null list of aggregate types is rejected.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNullAggregateTypesWhenErasingThenThrowsArgumentNullException()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(
            () => eraser.EraseOrganizationAsync("org-01", null!, TestContext.Current.CancellationToken));

        Assert.Equal("aggregateTypes", exception.ParamName);
    }

    /// <summary>
    /// An empty list of aggregate types is rejected: it would erase nothing, which is never what was meant.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyAggregateTypesWhenErasingThenThrowsArgumentException()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => eraser.EraseOrganizationAsync("org-01", [], TestContext.Current.CancellationToken));

        Assert.Equal("aggregateTypes", exception.ParamName);
    }

    /// <summary>
    /// A null or blank aggregate type in the list is rejected, even next to a valid one.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GivenNullOrBlankAggregateTypeWhenErasingThenThrowsArgumentException(string? aggregateType)
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => eraser.EraseOrganizationAsync(
                "org-01",
                ["sales.order", aggregateType!],
                TestContext.Current.CancellationToken));

        Assert.Equal("aggregateTypes", exception.ParamName);
    }

    /// <summary>
    /// An aggregate type whose table name breaks the rules is rejected, and named in the message.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(InvalidAggregateTypes))]
    public async Task GivenInvalidAggregateTypeWhenErasingThenThrowsArgumentException(string aggregateType)
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => eraser.EraseOrganizationAsync(
                "org-01",
                ["sales.order", aggregateType],
                TestContext.Current.CancellationToken));

        Assert.Equal("aggregateTypes", exception.ParamName);
        Assert.Contains(aggregateType, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An aggregate type whose table name is exactly as long as allowed passes the checks: the erasure gets as far as
    /// connecting, which fails, as nothing listens there.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLongestValidAggregateTypeWhenErasingThenPassesTheChecks()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        await Assert.ThrowsAsync<NpgsqlException>(
            () => eraser.EraseOrganizationAsync(
                "org-01",
                ["sales.order", new string('a', JournalTableName.MaxBytes)],
                TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// An invalid organization is rejected by the overload by aggregate type too.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenInvalidOrganizationWhenErasingByAggregateTypeThenThrowsArgumentException()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        var eraser = new PostgreSqlJournalEraser(dataSource);

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => eraser.EraseOrganizationAsync(
                "org-01/order-01",
                ["sales.order"],
                TestContext.Current.CancellationToken));

        Assert.Equal("organization", exception.ParamName);
    }
}
