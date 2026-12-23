// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL.JournalStoreDatabase;

/// <summary>
/// Tests erasing an organization from the journal on PostgreSQL: every journal table in the catalog, in one
/// transaction. Each test has a database of its own.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class PostgreSqlJournalEraserTests(PostgreSqlContainerFixture postgres)
{
    private static readonly JournalStreamId Order = new("sales.order", "org-01", "order-01");

    private static readonly JournalStreamId Invoice = new("sales.invoice", "org-01", "invoice-01");

    /// <summary>
    /// Erasing an organization deletes its events from every journal table, and no other organization's.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoOrganizationsInTwoTablesWhenErasingOneThenOnlyItsEventsAreDeleted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_two_organizations", cancellationToken);
        await using var services = CreateEraserServices(database.DataSource);
        var store = services.GetRequiredService<IJournalStore>();
        await AppendBothOrganizationsAsync(store, cancellationToken);

        var erased = await services.GetRequiredService<IJournalEraser>()
            .EraseOrganizationAsync("org-01", cancellationToken);

        Assert.Equal(3, erased);
        Assert.Empty(await store.ReadAsync(Order, cancellationToken).ToListAsync(cancellationToken));
        Assert.Empty(await store.ReadAsync(Invoice, cancellationToken).ToListAsync(cancellationToken));
        Assert.Equal(2, await CountAsync(database, "org-02", cancellationToken));
    }

    /// <summary>
    /// Erasing an organization with no events deletes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOrganizationWithoutEventsWhenErasingThenReturnsZero()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_no_events", cancellationToken);
        await using var services = CreateEraserServices(database.DataSource);
        await AppendBothOrganizationsAsync(services.GetRequiredService<IJournalStore>(), cancellationToken);

        var erased = await services.GetRequiredService<IJournalEraser>()
            .EraseOrganizationAsync("org-03", cancellationToken);

        Assert.Equal(0, erased);
        Assert.Equal(5, await CountAsync(database, organization: null, cancellationToken));
    }

    /// <summary>
    /// A catalog row whose table isn't the one its aggregate type derives is never trusted: the erasure throws, and
    /// deletes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCatalogRowNamingAnotherTableWhenErasingThenThrowsAndDeletesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_broken_catalog", cancellationToken);
        await using var services = CreateEraserServices(database.DataSource);
        await AppendBothOrganizationsAsync(services.GetRequiredService<IJournalStore>(), cancellationToken);
        await database.ScalarAsync<object>(
            "UPDATE journals.aggregates SET aggregate_type = 'sales.quote' WHERE aggregate_type = 'sales.invoice'",
            cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => services.GetRequiredService<IJournalEraser>().EraseOrganizationAsync("org-01", cancellationToken));

        Assert.Contains("sales_invoice", exception.Message, StringComparison.Ordinal);
        Assert.Equal(5, await CountAsync(database, organization: null, cancellationToken));
    }

    /// <summary>
    /// The erasure is one transaction: when it can't delete from one table, it keeps what it deleted from another.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWithDeleteOnOneTableOnlyWhenErasingThenThrowsAndDeletesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_one_transaction", cancellationToken);
        await using (var setup = CreateEraserServices(database.DataSource))
        {
            await AppendBothOrganizationsAsync(setup.GetRequiredService<IJournalStore>(), cancellationToken);
        }

        // sales_invoice comes first in the catalog's order, and the silo's role may only delete from it.
        await database.ScalarAsync<object>(
            $"GRANT SELECT, DELETE ON journals.sales_invoice TO {M20261221130000CreateSalesOrderJournal.Role}",
            cancellationToken);
        await using var siloRole = CreateSiloRoleDataSource(database);
        await using var services = CreateEraserServices(siloRole);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => services.GetRequiredService<IJournalEraser>().EraseOrganizationAsync("org-01", cancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        Assert.Equal(5, await CountAsync(database, organization: null, cancellationToken));
    }

    /// <summary>
    /// Erasing an organization deletes its snapshots from every snapshot table too, and no other organization's. The
    /// number returned is still the number of events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsOfTwoOrganizationsWhenErasingOneThenOnlyItsSnapshotsAreDeleted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_snapshots", cancellationToken);
        await using var services = CreateEraserServices(database.DataSource);
        await AppendBothOrganizationsAsync(services.GetRequiredService<IJournalStore>(), cancellationToken);
        await WriteSnapshotsAsync(services.GetRequiredService<IJournalSnapshotStore>(), cancellationToken);

        var erased = await services.GetRequiredService<IJournalEraser>()
            .EraseOrganizationAsync("org-01", cancellationToken);

        Assert.Equal(3, erased);
        Assert.Equal(0, await CountSnapshotsAsync(database, "org-01", cancellationToken));
        Assert.Equal(2, await CountSnapshotsAsync(database, "org-02", cancellationToken));
    }

    /// <summary>
    /// A role that may delete events but not snapshots can't erase: the erasure throws, and deletes neither.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWithoutDeleteOnSnapshotsWhenErasingThenThrowsAndDeletesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "eraser_no_snapshot_delete", cancellationToken);
        await using (var setup = CreateEraserServices(database.DataSource))
        {
            await AppendBothOrganizationsAsync(setup.GetRequiredService<IJournalStore>(), cancellationToken);
            await WriteSnapshotsAsync(setup.GetRequiredService<IJournalSnapshotStore>(), cancellationToken);
        }

        await database.ScalarAsync<object>(
            $"GRANT SELECT, DELETE ON journals.sales_invoice, journals.sales_order TO {M20261221130000CreateSalesOrderJournal.Role}",
            cancellationToken);
        await using var siloRole = CreateSiloRoleDataSource(database);
        await using var services = CreateEraserServices(siloRole);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => services.GetRequiredService<IJournalEraser>().EraseOrganizationAsync("org-01", cancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
        Assert.Equal(5, await CountAsync(database, organization: null, cancellationToken));
        Assert.Equal(2, await CountSnapshotsAsync(database, "org-01", cancellationToken));
    }

    private static ServiceProvider CreateEraserServices(NpgsqlDataSource dataSource) =>
        new ServiceCollection()
            .AddSingleton(dataSource)
            .AddCairnPostgreSqlJournal()
            .AddCairnPostgreSqlJournalEraser()
            .BuildServiceProvider();

    // org-01: two orders and one invoice; org-02: one of each.
    private static async Task AppendBothOrganizationsAsync(IJournalStore store, CancellationToken cancellationToken)
    {
        Assert.True(await store.AppendAsync(Order, 0, [CreateEvent(1), CreateEvent(2)], cancellationToken));
        Assert.True(await store.AppendAsync(Invoice, 0, [CreateEvent(3)], cancellationToken));
        Assert.True(await store.AppendAsync(Order with { Organization = "org-02" }, 0, [CreateEvent(4)], cancellationToken));
        Assert.True(await store.AppendAsync(Invoice with { Organization = "org-02" }, 0, [CreateEvent(5)], cancellationToken));
    }

    // A snapshot of each of the four streams, at its last event.
    private static async Task WriteSnapshotsAsync(IJournalSnapshotStore snapshots, CancellationToken cancellationToken)
    {
        foreach (var (stream, version) in new[]
        {
            (Order, 2), (Invoice, 1), (Order with { Organization = "org-02" }, 1), (Invoice with { Organization = "org-02" }, 1),
        })
        {
            Assert.True(await snapshots.WriteSnapshotAsync(
                stream,
                new JournalSnapshot(version, 1, "hash-a", "{}"u8.ToArray()),
                cancellationToken));
        }
    }

    private static async Task<long> CountSnapshotsAsync(
        JournalDatabase database,
        string organization,
        CancellationToken cancellationToken) =>
        await database.ScalarAsync<long>(
            """
            SELECT (SELECT count(*) FROM snapshots.sales_order WHERE organization = $1)
                 + (SELECT count(*) FROM snapshots.sales_invoice WHERE organization = $1)
            """,
            cancellationToken,
            organization);

    private static async Task<long> CountAsync(
        JournalDatabase database,
        string? organization,
        CancellationToken cancellationToken) =>
        await database.ScalarAsync<long>(
            """
            SELECT (SELECT count(*) FROM journals.sales_order WHERE $1::text IS NULL OR organization = $1)
                 + (SELECT count(*) FROM journals.sales_invoice WHERE $1::text IS NULL OR organization = $1)
            """,
            cancellationToken,
            organization ?? (object)DBNull.Value);
}
