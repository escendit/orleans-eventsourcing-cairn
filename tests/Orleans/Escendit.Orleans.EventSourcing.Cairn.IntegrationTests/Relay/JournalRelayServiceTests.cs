// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using OptOut = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceOptOut.M20261221130200OptSalesInvoiceOut;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;

/// <summary>
/// Runs the relay end to end on PostgreSQL, the loop and the transaction horizon together, as the relay's role:
/// appends that commit out of <c>position</c> order are all published, a failing publisher is retried, and a restart
/// resumes without loss.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalRelayServiceTests(PostgreSqlContainerFixture postgres)
{
    private const string Relay = "orders-to-streams";

    /// <summary>
    /// Events that commit out of <c>position</c> order, of two aggregate types, are all published, each stream in
    /// version order, through a publisher that fails twice first; each batch is acknowledged only once published.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendsCommittingOutOfOrderAndAFailingPublisherWhenRelayingThenAllArePublished()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_service_publish", cancellationToken);
        var observed = new ObservedRelay(journal, failures: 2);
        await using (var early = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken))
        {
            await journal.AppendAsync("sales.order", "order-02", 1, 2, cancellationToken);
            await journal.AppendAsync("sales.invoice", "invoice-01", 1, 3, cancellationToken);
            await early.CommitAsync(cancellationToken);
        }

        await journal.AppendAsync("sales.order", "order-01", 2, 4, cancellationToken);
        await using (var relay = await StartAsync(journal, observed, cancellationToken))
        {
            await observed.WaitForAcknowledgedAsync(4, cancellationToken);
            await observed.WaitForAcknowledgedAsync(3, cancellationToken);
        }

        Assert.Equal(2, observed.Failed);
        Assert.Equal(
            [1, 2, 4],
            observed.Published.Where(published => published.AggregateType == "sales.order").SelectMany(published => published.Numbers));
        Assert.Equal(
            [3],
            observed.Published.Where(published => published.AggregateType == "sales.invoice").SelectMany(published => published.Numbers));
    }

    /// <summary>
    /// A relay that's stopped and started again publishes what was appended meanwhile, and nothing it had published
    /// and acknowledged before.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelayedEventsWhenRestartingThenPublishesOnlyWhatCameAfter()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_service_restart", cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 1, 1, cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 2, 2, cancellationToken);
        var before = new ObservedRelay(journal);
        await using (var relay = await StartAsync(journal, before, cancellationToken))
        {
            await before.WaitForAcknowledgedAsync(2, cancellationToken);
        }

        await journal.AppendAsync("sales.order", "order-01", 3, 3, cancellationToken);
        var after = new ObservedRelay(journal);
        await using (var relay = await StartAsync(journal, after, cancellationToken))
        {
            await after.WaitForAcknowledgedAsync(3, cancellationToken);
        }

        Assert.Equal([1, 2], before.Published.SelectMany(published => published.Numbers));
        Assert.Equal([3], after.Published.SelectMany(published => published.Numbers));
    }

    /// <summary>
    /// A relay whose role can't read one of its tables publishes nothing, not even the tables it can read, until the
    /// grant is fixed; then it publishes from the first event.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingGrantWhenStartingThenPublishesNothingUntilItIsGranted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_service_grant", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON TABLE journals.sales_invoice FROM {RelayAll.Role}",
            cancellationToken);
        await journal.AppendAsync("sales.order", "order-01", 1, 1, cancellationToken);
        var observed = new ObservedRelay(journal);
        await using (var relay = await StartAsync(journal, observed, cancellationToken))
        {
            await observed.WaitForValidationsAsync(2, cancellationToken);
            Assert.Empty(observed.Published);

            await journal.Database.ScalarAsync<object>(
                $"GRANT SELECT ON TABLE journals.sales_invoice TO {RelayAll.Role}",
                cancellationToken);
            await observed.WaitForAcknowledgedAsync(1, cancellationToken);
        }

        Assert.Equal([1], observed.Published.SelectMany(published => published.Numbers));
    }

    /// <summary>
    /// Opting an aggregate type out while the relay reads it stops only that type: the others go on being published,
    /// and the silo goes on appending to it. Opted in again, it's published again from its first event, since opting
    /// out deleted its checkpoints.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelayedTypeWhenOptingItOutAndInAgainThenTheOthersGoOnAndItStartsAgainFromItsFirstEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "relay_service_opt_out", cancellationToken);
        var optOut = typeof(OptOut).Namespace!;
        await journal.AppendAsync("sales.order", "order-01", 1, 1, cancellationToken);
        await journal.AppendAsync("sales.invoice", "invoice-01", 1, 2, cancellationToken);
        var observed = new ObservedRelay(journal);
        await using (var relay = await StartAsync(journal, observed, cancellationToken))
        {
            await observed.WaitForAcknowledgedAsync(1, cancellationToken);
            await observed.WaitForAcknowledgedAsync(2, cancellationToken);

            journal.Database.MigrateApplicationUp(optOut);
            await journal.AppendAsync("sales.invoice", "invoice-01", 2, 4, cancellationToken);
            await journal.AppendAsync("sales.order", "order-01", 2, 3, cancellationToken);
            await observed.WaitForAcknowledgedAsync(3, cancellationToken);
            Assert.DoesNotContain(4, observed.Published.SelectMany(published => published.Numbers));

            journal.Database.MigrateApplicationDown(optOut, 20261221130100);
            await observed.WaitForAcknowledgedAsync(4, cancellationToken);
        }

        Assert.Equal(
            [1, 3],
            observed.Published.Where(published => published.AggregateType == "sales.order").SelectMany(published => published.Numbers));
        Assert.Equal(
            [2, 2, 4],
            observed.Published.Where(published => published.AggregateType == "sales.invoice").SelectMany(published => published.Numbers));
    }

    private static async Task<RunningRelay> StartAsync(
        RelayJournal journal,
        ObservedRelay observed,
        CancellationToken cancellationToken)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(journal.Time)
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => observed)
                .UseStrategy(_ => observed.Observe(journal.CreateStrategy(Relay)))
                .Configure(options =>
                {
                    options.PublishRetryInitialDelay = TimeSpan.FromSeconds(1);
                    options.PublishRetryMaxDelay = TimeSpan.FromSeconds(4);
                }))
            .BuildServiceProvider();
        var running = new RunningRelay(services, new ClockPump(journal.Time, cancellationToken));
        await running.Service.StartAsync(cancellationToken);
        return running;
    }

    // A relay's hosted service, with its services and the pump that moves the clock on, stopped together.
    private sealed class RunningRelay(ServiceProvider services, ClockPump pump) : IAsyncDisposable
    {
        public IHostedService Service { get; } = services.GetServices<IHostedService>().Single();

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None);
            await pump.DisposeAsync();
            await services.DisposeAsync();
        }
    }
}
