// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests a journal aggregate's snapshots on <c>Microsoft.Orleans.TestingHost</c>, on PostgreSQL: an activation from a
/// snapshot and the events after it gives the state and version of a full replay, and a snapshot that's stale, gone,
/// or unreadable falls back to a full replay, which heals it in the background. Background writes are waited for
/// through the silo's signalling snapshot store, never on a delay.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournaledAggregateSnapshotTests(PostgreSqlContainerFixture postgres)
{
    private const int Every = 3;

    // After the script: placed for 80.00 CHF, with lines of 2, 3, and 4, at version 4, and a snapshot at version 3.
    private static readonly SalesOrderView AfterScript = new(4, true, 80.00m, "CHF", 9);

    /// <summary>
    /// After deactivation, the aggregate activates from its snapshot and the event after it, to the state and version
    /// it had, and that a full replay gives.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenASnapshotWhenTheGrainIsReactivatedThenItHasTheStateAndVersionOfAFullReplay()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StartAsync("snapshot_replay", cancellationToken);
        var order = silo.Order("org-01/order-01");
        var before = await RunScriptAsync(silo, order, cancellationToken);

        await order.Deactivate(cancellationToken);
        var after = await order.GetView(cancellationToken);

        Assert.Equal(AfterScript, before);
        Assert.Equal(before, after);
        Assert.Equal(3, await SnapshotVersionAsync(silo, cancellationToken));
        Assert.False(silo.Snapshots.HasWrite());
    }

    /// <summary>
    /// The activation reads the snapshot's data, not the events before it: a snapshot changed by hand, at the same
    /// event, shows in the state.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenASnapshotWhenTheGrainIsReactivatedThenItStartsFromTheSnapshotsData()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StartAsync("snapshot_data", cancellationToken);
        var order = silo.Order("org-01/order-01");
        await RunScriptAsync(silo, order, cancellationToken);
        await order.Deactivate(cancellationToken);
        await silo.Database.ScalarAsync<object>(
            """UPDATE snapshots.sales_order SET data = '{"placed":true,"amount":80.00,"currency":"CHF","quantity":100}'""",
            cancellationToken);

        var after = await order.GetView(cancellationToken);

        Assert.Equal(AfterScript with { Quantity = 104 }, after);
    }

    /// <summary>
    /// A snapshot of another state version, of another state hash, at another event, or gone, is ignored: the
    /// activation replays every event to the right state, and writes the corrective snapshot in the background.
    /// </summary>
    /// <param name="breakTheSnapshot">The change to the snapshot, run by the owner.</param>
    /// <param name="database">The database name.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("UPDATE snapshots.sales_order SET state_version = 2", "snapshot_stale_version")]
    [InlineData("UPDATE snapshots.sales_order SET state_hash = 'another'", "snapshot_stale_hash")]
    [InlineData("UPDATE snapshots.sales_order SET event_id = '01940000-0000-7000-8000-000000000099'", "snapshot_other_event")]
    [InlineData("DELETE FROM snapshots.sales_order", "snapshot_deleted")]
    public async Task GivenAnUnusableSnapshotWhenTheGrainIsReactivatedThenItReplaysAndHeals(
        string breakTheSnapshot,
        string database)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StartAsync(database, cancellationToken);
        var order = silo.Order("org-01/order-01");
        await RunScriptAsync(silo, order, cancellationToken);
        await order.Deactivate(cancellationToken);
        await silo.Database.ScalarAsync<object>(breakTheSnapshot, cancellationToken);

        var after = await order.GetView(cancellationToken);
        var healed = await silo.Snapshots.NextWriteAsync(cancellationToken);

        Assert.Equal(AfterScript, after);
        Assert.Equal((4, true), (healed.Snapshot.Version, healed.Written));
        Assert.Equal(4, await SnapshotVersionAsync(silo, cancellationToken));
        Assert.Equal(1, await silo.Database.ScalarAsync<int>("SELECT state_version FROM snapshots.sales_order", cancellationToken));
    }

    /// <summary>
    /// A snapshot the silo's role can no longer read, after the silo started, is a read that fails: the journal
    /// alone answers the activation.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTheSnapshotTableUnreadableWhenTheGrainIsReactivatedThenTheJournalAnswersTheRead()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var silo = await StartAsync("snapshot_unreadable", cancellationToken);
        var order = silo.Order("org-01/order-01");
        await RunScriptAsync(silo, order, cancellationToken);
        await order.Deactivate(cancellationToken);
        await silo.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON snapshots.sales_order FROM {M20261221130000CreateSalesOrderJournal.Role}",
            cancellationToken);

        var after = await order.GetView(cancellationToken);

        Assert.Equal(AfterScript, after);
    }

    private static async Task<long?> SnapshotVersionAsync(AggregateSilo silo, CancellationToken cancellationToken) =>
        await silo.Database.ScalarAsync<int>("SELECT version FROM snapshots.sales_order", cancellationToken);

    // Places the order and adds three lines; the command that reaches version 3 writes a snapshot, before it returns.
    private static async Task<SalesOrderView> RunScriptAsync(
        AggregateSilo silo,
        ISalesOrderGrain order,
        CancellationToken cancellationToken)
    {
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(80.00m, "CHF", cancellationToken);
        await order.AddLine("sku-1", 2, cancellationToken);
        await order.AddLine("sku-2", 3, cancellationToken);
        await order.AddLine("sku-3", 4, cancellationToken);
        var written = await silo.Snapshots.NextWriteAsync(cancellationToken);
        Assert.Equal((3, true), (written.Snapshot.Version, written.Written));
        return await order.GetView(cancellationToken);
    }

    private Task<AggregateSilo> StartAsync(string database, CancellationToken cancellationToken) =>
        AggregateSilo.StartAsync(postgres, JournalProvider.CustomStorageWithSnapshots, database, Every, cancellationToken);
}
