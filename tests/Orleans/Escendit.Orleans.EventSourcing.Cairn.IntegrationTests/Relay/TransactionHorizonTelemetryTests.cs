// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;

/// <summary>
/// Tests the transaction horizon's own measures (ADR 0008): the age of the oldest committed event it holds back, and
/// the age of the oldest transaction holding it back, which the relay's role sees only with
/// <c>pg_read_all_stats</c>.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class TransactionHorizonTelemetryTests(PostgreSqlContainerFixture postgres)
{
    private const string Relay = "orders-to-streams";
    private const string HeldEventAge = "cairn.relay.horizon.held_event.age";
    private const string TransactionAge = "cairn.relay.horizon.transaction.age";

    /// <summary>
    /// An event committed behind a transaction that's still open is held back: once the claim has caught up with the
    /// horizon, its age is reported for the partition. The open transaction is another role's, which the relay's role
    /// can't see, so its age isn't. Once the claim ends, neither is reported.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventHeldBackWhenCaughtUpThenReportsItsAgeAndNoTransactionItCannotSee()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_held_event", cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());

        await using (var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken))
        {
            await HoldEventBackAsync(journal, cancellationToken);
            var claim = await ClaimAndCatchUpAsync(journal, services, cancellationToken);
            await using (claim)
            {
                var held = Assert.Single(gauges.Observe(HeldEventAge));
                Assert.InRange(held.Value, 3_600, 7_200);
                Assert.Equal(Relay, held.Tags["cairn.relay.name"]);
                Assert.Equal("sales.order", held.Tags["cairn.aggregate.type"]);
                Assert.Empty(gauges.Observe(TransactionAge));
            }
        }

        Assert.Empty(gauges.Observe(HeldEventAge));
    }

    /// <summary>
    /// A relay role with <c>pg_read_all_stats</c> sees the other role's open transaction, and reports its age.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenReadAllStatsWhenCaughtUpThenReportsTheOpenTransactionsAge()
    {
        const string Role = "journal_relay_stats";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_transaction_age", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"""
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = '{Role}') THEN
                    CREATE ROLE {Role} NOLOGIN;
                END IF;
            END $$;
            GRANT {RelayAll.Role} TO {Role};
            GRANT pg_read_all_stats TO {Role};
            """,
            cancellationToken);
        await using var dataSource = RelayJournal.CreateRoleDataSource(journal.Database, Role);
        var services = journal.CreateRelayServices(Relay, dataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());

        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        await using (await ClaimAndCatchUpAsync(journal, services, cancellationToken))
        {
            var transaction = Assert.Single(gauges.Observe(TransactionAge));
            Assert.True(transaction.Value > 0, $"The transaction's age is {transaction.Value} s.");
            Assert.Equal("sales.order", transaction.Tags["cairn.aggregate.type"]);
        }
    }

    /// <summary>
    /// A claim that starts behind measures on its first read, a batch with more after it, without waiting to catch up
    /// (#73). Within <c>PollMaxDelay</c> it doesn't measure again, so the measure it took stays reported once a full
    /// batch reaches the horizon (ADR 0010), without waiting for a read that finds nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBacklogAnExactMultipleOfTheBatchSizeWhenReadingThenMeasuresOnFirstReadAndKeepsItCaughtUp()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_caught_up", cancellationToken);
        for (var version = 1; version <= 4; version++)
        {
            await journal.AppendAsync("sales.order", "order-03", version, version + 2, cancellationToken);
        }

        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, horizon => horizon.BatchSize = 2);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        await using var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        Assert.True(await reading.MoveNextAsync());
        var first = reading.Current;
        var behind = gauges.Observe(HeldEventAge);
        Assert.True(await reading.MoveNextAsync());
        var last = reading.Current;
        var caughtUp = gauges.Observe(HeldEventAge);

        Assert.Equal([true, false], [first.HasMore, last.HasMore]);
        Assert.Equal(2, last.Events.Count);
        var held = Assert.Single(behind);
        Assert.InRange(held.Value, 3_600, 7_200);
        Assert.Equal(held.Value, Assert.Single(caughtUp).Value);
    }

    /// <summary>
    /// A claim that works through a backlog, every read a full batch, while a transaction holds the horizon back,
    /// still measures what holds it back, at most once per <c>PollMaxDelay</c>: the gauges follow the held event
    /// while the claim is behind, rather than keep a value from before the backlog (#73).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBacklogWhileTransactionHoldsHorizonBackWhenReadingFullBatchesThenMeasuresOncePerPollMaxDelay()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_behind", cancellationToken);
        for (var version = 1; version <= 7; version++)
        {
            await journal.AppendAsync("sales.order", "order-03", version, version + 2, cancellationToken);
        }

        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, horizon => horizon.BatchSize = 2);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        await using var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        Assert.True(await reading.MoveNextAsync());
        var first = reading.Current;
        var behind = gauges.Observe(HeldEventAge);
        await journal.Database.ScalarAsync<object>(
            "UPDATE journals.sales_order SET recorded_at = now() - interval '2 hours' WHERE aggregate_id = 'order-02'",
            cancellationToken);
        Assert.True(await reading.MoveNextAsync());
        var second = reading.Current;
        var throttled = gauges.Observe(HeldEventAge);
        journal.Time.Advance(RelayJournal.PollDelay);
        Assert.True(await reading.MoveNextAsync());
        var third = reading.Current;
        var measuredAgain = gauges.Observe(HeldEventAge);

        Assert.Equal([true, true, true], [first.HasMore, second.HasMore, third.HasMore]);
        var held = Assert.Single(behind);
        Assert.InRange(held.Value, 3_600, 7_200);
        Assert.Equal(held.Value, Assert.Single(throttled).Value);
        Assert.InRange(Assert.Single(measuredAgain).Value, 7_200, 10_800);
    }

    /// <summary>
    /// A measure that the database refuses, here because the relay's role can't read <c>pg_prepared_xacts</c>, doesn't
    /// stop a claim that's behind: every read of the backlog is yielded, the claim isn't lost, and nothing is reported
    /// (#73).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMeasureRefusedWhenReadingFullBatchesThenReadsOnWithoutReporting()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_refused", cancellationToken);
        for (var version = 1; version <= 5; version++)
        {
            await journal.AppendAsync("sales.order", "order-03", version, version + 2, cancellationToken);
        }

        await journal.Database.ScalarAsync<object>(
            "REVOKE SELECT ON pg_catalog.pg_prepared_xacts FROM PUBLIC",
            cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, horizon => horizon.BatchSize = 2);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        await using var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        Assert.True(await reading.MoveNextAsync());
        var first = reading.Current;
        journal.Time.Advance(RelayJournal.PollDelay);
        Assert.True(await reading.MoveNextAsync());
        var second = reading.Current;

        Assert.Equal([true, true], [first.HasMore, second.HasMore]);
        Assert.Equal([2, 2], [first.Events.Count, second.Events.Count]);
        Assert.False(claim.Lost.IsCancellationRequested);
        Assert.Empty(gauges.Observe(HeldEventAge));
        Assert.Empty(gauges.Observe(TransactionAge));
    }

    /// <summary>
    /// A claim whose batch the relay holds, as it does while it retries a publish, goes on measuring what holds the
    /// horizon back, once per <c>PollMaxDelay</c>, without reading on (#77): the gauges follow the held event while no
    /// batch is read. Disposing the claim while it holds the batch stops the measures, and removes the gauges.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchHeldWhileTransactionHoldsHorizonBackWhenPollMaxDelayPassesThenMeasuresAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held", cancellationToken);
        await journal.AppendAsync("sales.order", "order-03", 1, 3, cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            Assert.True(await reading.MoveNextAsync());
            var batch = reading.Current;
            await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
            var read = gauges.Observe(HeldEventAge);
            await RedateHeldEventAsync(journal, hours: 2, cancellationToken);
            journal.Time.Advance(RelayJournal.PollDelay);
            await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
            var held = gauges.Observe(HeldEventAge);
            await RedateHeldEventAsync(journal, hours: 3, cancellationToken);
            journal.Time.Advance(RelayJournal.PollDelay);
            await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
            var heldLonger = gauges.Observe(HeldEventAge);
            await claim.DisposeAsync();
            var released = gauges.Observe(HeldEventAge);

            Assert.Equal([3], batch.Events.Select(journal.NumberOf));
            Assert.InRange(Assert.Single(read).Value, 3_600, 7_200);
            Assert.InRange(Assert.Single(held).Value, 7_200, 10_800);
            Assert.InRange(Assert.Single(heldLonger).Value, 10_800, 14_400);
            Assert.Empty(released);
        }
        finally
        {
            await reading.DisposeAsync();
            await claim.DisposeAsync();
        }
    }

    /// <summary>
    /// A measure taken while the relay held a batch counts towards <c>PollMaxDelay</c>: the read that follows it within
    /// that time doesn't measure again, so the claim still measures at most once per <c>PollMaxDelay</c> (#73, #77).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMeasureWhileBatchHeldWhenReadingWithinPollMaxDelayThenDoesNotMeasureAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held_throttled", cancellationToken);
        for (var version = 1; version <= 4; version++)
        {
            await journal.AppendAsync("sales.order", "order-03", version, version + 2, cancellationToken);
        }

        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, horizon => horizon.BatchSize = 2);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        await using var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        Assert.True(await reading.MoveNextAsync());
        var first = reading.Current;
        await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
        await RedateHeldEventAsync(journal, hours: 2, cancellationToken);
        journal.Time.Advance(RelayJournal.PollDelay);
        await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
        var held = gauges.Observe(HeldEventAge);
        await RedateHeldEventAsync(journal, hours: 3, cancellationToken);
        Assert.True(await reading.MoveNextAsync());
        var second = reading.Current;
        var readAfter = gauges.Observe(HeldEventAge);

        Assert.Equal([true, false], [first.HasMore, second.HasMore]);
        var measured = Assert.Single(held);
        Assert.InRange(measured.Value, 7_200, 10_800);
        Assert.Equal(measured.Value, Assert.Single(readAfter).Value);
    }

    /// <summary>
    /// A measure the database refuses while the relay holds a batch, here because the relay's role can't read
    /// <c>pg_prepared_xacts</c>, doesn't stop the claim: it goes on waiting to measure, nothing is reported, the claim
    /// isn't lost, and the batch is acknowledged and the next one read (#77).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMeasureRefusedWhileBatchHeldWhenAcknowledgingThenReadsOnWithoutReporting()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held_refused", cancellationToken);
        for (var version = 1; version <= 4; version++)
        {
            await journal.AppendAsync("sales.order", "order-03", version, version + 2, cancellationToken);
        }

        await journal.Database.ScalarAsync<object>(
            "REVOKE SELECT ON pg_catalog.pg_prepared_xacts FROM PUBLIC",
            cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, horizon => horizon.BatchSize = 2);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        await using var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);

        Assert.True(await reading.MoveNextAsync());
        var first = reading.Current;
        await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
        journal.Time.Advance(RelayJournal.PollDelay);
        await WaitForHeldBatchMeasureAsync(journal, cancellationToken);

        // Acknowledged as the measure falls due: the two share the connection, one statement at a time.
        journal.Time.Advance(RelayJournal.PollDelay);
        await claim.AcknowledgeAsync(first, cancellationToken);
        Assert.True(await reading.MoveNextAsync());
        var second = reading.Current;

        Assert.Equal([3, 4], first.Events.Select(journal.NumberOf));
        Assert.Equal([5, 6], second.Events.Select(journal.NumberOf));
        Assert.False(claim.Lost.IsCancellationRequested);
        Assert.Empty(gauges.Observe(HeldEventAge));
        Assert.Empty(gauges.Observe(TransactionAge));
    }

    /// <summary>
    /// A relay that stops while it holds a batch, its read token cancelled, ends the held batch's measures: the claim
    /// reads no further, ends as a cancelled wait does, and disposes cleanly, removing the gauges (#77).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchHeldWhenRelayStopsThenEndsCancelledAndDisposes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held_stopped", cancellationToken);
        await journal.AppendAsync("sales.order", "order-03", 1, 3, cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var reading = claim.ReadAsync(stopping.Token).GetAsyncEnumerator(stopping.Token);
        try
        {
            Assert.True(await reading.MoveNextAsync());
            await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
            var measured = gauges.Observe(HeldEventAge);
            await stopping.CancelAsync();
            journal.Time.Advance(RelayJournal.PollDelay);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reading.MoveNextAsync());
            var lost = claim.Lost.IsCancellationRequested;
            var disposing = await Record.ExceptionAsync(async () =>
            {
                await reading.DisposeAsync();
                await claim.DisposeAsync();
            });

            Assert.Single(measured);
            Assert.False(lost);
            Assert.Null(disposing);
            Assert.Empty(gauges.Observe(HeldEventAge));
        }
        finally
        {
            await claim.DisposeAsync();
        }
    }

    /// <summary>
    /// A measure taken while the relay holds a batch that finds the claim's connection ended loses the claim, as a read
    /// would, before any lock check falls due: the relay sees <see cref="IRelayClaim.Lost"/>, the measures stop, and the
    /// claim disposes cleanly, removing the gauges (#77).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchHeldWhenMeasureFindsConnectionEndedThenLosesClaimAndDisposes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held_broken", cancellationToken);
        await journal.AppendAsync("sales.order", "order-03", 1, 3, cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var (claim, reading) = await HoldFirstBatchAsync(journal, services, cancellationToken);
        try
        {
            var measured = gauges.Observe(HeldEventAge);
            await journal.LoseClaimsAsync(cancellationToken);

            // Only the measure's wait falls due: the lock check's is LockCheckInterval away.
            journal.Time.Advance(RelayJournal.PollDelay);
            await WaitUntilLostAsync(claim, cancellationToken);
            var disposing = await DisposeHeldAsync(claim, reading);

            Assert.Single(measured);
            Assert.Null(disposing);
            Assert.Empty(gauges.Observe(HeldEventAge));
        }
        finally
        {
            await claim.DisposeAsync();
        }
    }

    /// <summary>
    /// A claim lost while the relay holds a batch, here because its connection ends, stops measuring, even when the
    /// token it reads with doesn't follow <see cref="IRelayClaim.Lost"/>: the held batch's next wait doesn't measure on
    /// the broken connection, and the claim still disposes cleanly, removing the gauges (#77).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchHeldWhenClaimIsLostThenStopsMeasuringAndDisposes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_held_lost", cancellationToken);
        await journal.AppendAsync("sales.order", "order-03", 1, 3, cancellationToken);
        var services = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(services.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var (claim, reading) = await HoldFirstBatchAsync(journal, services, cancellationToken);
        Exception? disposing;
        try
        {
            await journal.LoseClaimsAsync(cancellationToken);

            // The lock check's timer was armed with the claim, and skipped by the wait for the measure's.
            journal.Time.Advance(RelayJournal.LockCheckInterval);
            await WaitUntilLostAsync(claim, cancellationToken);
            journal.Time.Advance(RelayJournal.PollDelay);
            journal.Time.Advance(RelayJournal.PollDelay);
            disposing = await DisposeHeldAsync(claim, reading);
        }
        finally
        {
            await claim.DisposeAsync();
        }

        Assert.Null(disposing);
        Assert.Empty(gauges.Observe(HeldEventAge));
    }

    /// <summary>
    /// End to end, through the relay's loop: while the publisher keeps failing, and a transaction holds the horizon
    /// back, the gauges follow the held event rather than keep the value from before the broker failed (#77).
    /// </summary>
    /// <remarks>
    /// On demand, not in CI: it runs the relay on a <see cref="ClockPump"/>, and waits, a bounded real time, for the
    /// gauge to change. <see cref="GivenBatchHeldWhileTransactionHoldsHorizonBackWhenPollMaxDelayPassesThenMeasuresAgain"/>
    /// is the deterministic proof that runs in CI. Run this one when the claim's reading or the relay's loop changes.
    /// </remarks>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact(Explicit = true)]
    public async Task GivenPublisherThatKeepsFailingWhileTransactionHoldsHorizonBackWhenRelayingThenGaugesFollowTheHeldEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_measure_publish_retried", cancellationToken);
        await journal.AppendAsync("sales.order", "order-03", 1, 3, cancellationToken);
        var relayServices = journal.CreateRelayServices(Relay, journal.RelayDataSource, configure: null);
        using var gauges = new Gauges(relayServices.GetRequiredService<IMeterFactory>());
        await using var pending = await journal.BeginAppendAsync("order-01", 1, 1, cancellationToken);
        await HoldEventBackAsync(journal, cancellationToken);
        var observed = new ObservedRelay(journal, failures: int.MaxValue);
        await using (await StartRelayAsync(journal, relayServices, observed, cancellationToken))
        {
            // The relay holds the batch from here on: its publish has failed, and is retried.
            await WaitUntilAsync(() => observed.Failed > 0, cancellationToken);
            var before = await WaitForHeldEventAgeAsync(gauges, 3_600, 7_200, cancellationToken);
            await RedateHeldEventAsync(journal, hours: 2, cancellationToken);
            var after = await WaitForHeldEventAgeAsync(gauges, 7_200, 10_800, cancellationToken);

            Assert.InRange(before, 3_600, 7_200);
            Assert.InRange(after, 7_200, 10_800);
            Assert.Empty(observed.Published);
        }
    }

    // Starts the relay's loop on the strategy of a relay's services, publishing to a publisher of the test's, on a
    // clock pump; disposing it stops the loop, then the pump.
    private static async Task<IAsyncDisposable> StartRelayAsync(
        RelayJournal journal,
        IServiceProvider relayServices,
        ObservedRelay publisher,
        CancellationToken cancellationToken)
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(journal.Time)
            .AddLogging()
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => publisher)
                .UseStrategy(_ => relayServices.GetRequiredKeyedService<IJournalRelayStrategy>(Relay))
                .Configure(options =>
                {
                    options.PublishRetryInitialDelay = TimeSpan.FromSeconds(1);
                    options.PublishRetryMaxDelay = TimeSpan.FromSeconds(4);
                }))
            .BuildServiceProvider();
        var service = services.GetServices<IHostedService>()
            .Single(hosted => hosted.GetType().Assembly == typeof(JournalRelayOptions).Assembly);
        var running = new RunningRelay(services, service, new ClockPump(journal.Time, cancellationToken));
        await service.StartAsync(cancellationToken);
        return running;
    }

    // Waits, a bounded real time, until the claim waits PollMaxDelay for its next measure while the relay holds a
    // batch: once after it yields the batch, and again after each measure. Without that wait, it fails, not hangs.
    private static Task WaitForHeldBatchMeasureAsync(RelayJournal journal, CancellationToken cancellationToken) =>
        journal.WaitForTimerAsync(RelayJournal.PollDelay, cancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

    // Claims sales.order and reads its first batch, then holds it, as a publish retried does, until the claim waits to
    // measure. The test disposes both.
    private static async Task<(IRelayClaim Claim, IAsyncEnumerator<RelayBatch> Reading)> HoldFirstBatchAsync(
        RelayJournal journal,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        Assert.True(await reading.MoveNextAsync());
        await WaitForHeldBatchMeasureAsync(journal, cancellationToken);
        return (claim, reading);
    }

    // Waits, a bounded real time, until the claim is lost; at once if it is already. Without that, it fails, not hangs.
    private static async Task WaitUntilLostAsync(IRelayClaim claim, CancellationToken cancellationToken)
    {
        var lost = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = claim.Lost.Register(() => lost.TrySetResult());
        await lost.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
    }

    // Disposes the reading of a held batch, then its claim, as the relay does, and returns what either threw.
    private static ValueTask<Exception?> DisposeHeldAsync(IRelayClaim claim, IAsyncEnumerator<RelayBatch> reading) =>
        Record.ExceptionAsync(async () =>
        {
            await reading.DisposeAsync();
            await claim.DisposeAsync();
        });

    // Dates the held event, order-02, further back, so a measure taken after it is told apart from one before.
    private static async Task RedateHeldEventAsync(RelayJournal journal, int hours, CancellationToken cancellationToken) =>
        await journal.Database.ScalarAsync<object>(
            $"UPDATE journals.sales_order SET recorded_at = now() - interval '{hours} hours' WHERE aggregate_id = 'order-02'",
            cancellationToken);

    // Observes the held event's age of sales.order until it's in a range, as a relay on a clock pump measures it
    // whenever it gets to. The relay holds sales.invoice too, which holds nothing back.
    private static async Task<double> WaitForHeldEventAgeAsync(
        Gauges gauges,
        double from,
        double to,
        CancellationToken cancellationToken)
    {
        double? age = null;
        await WaitUntilAsync(
            () =>
            {
                age = gauges.Observe(HeldEventAge)
                    .Where(measure => Equals(measure.Tags["cairn.aggregate.type"], "sales.order"))
                    .Select(measure => (double?)measure.Value)
                    .SingleOrDefault();
                return age >= from && age <= to;
            },
            cancellationToken);
        return age ?? throw new InvalidOperationException("Nothing was measured.");
    }

    // Waits, a bounded real time, until a condition holds, for a relay on a clock pump: there's no signal to wait on,
    // so it yields between checks.
    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            bounded.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    // Commits an event behind the open transaction, and dates it an hour back, so its age is clear of the clock.
    private static async Task HoldEventBackAsync(RelayJournal journal, CancellationToken cancellationToken)
    {
        await journal.AppendAsync("sales.order", "order-02", 1, 2, cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "UPDATE journals.sales_order SET recorded_at = now() - interval '1 hour' WHERE aggregate_id = 'order-02'",
            cancellationToken);
    }

    // Claims sales.order, and reads until the claim waits to poll again: it has caught up with the horizon.
    private static async Task<IRelayClaim> ClaimAndCatchUpAsync(
        RelayJournal journal,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken)
            ?? throw new InvalidOperationException("The partition is held elsewhere.");
        var reading = claim.ReadAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        _ = reading.MoveNextAsync().AsTask();
        await journal.WaitForTimerAsync(RelayJournal.PollDelay, cancellationToken);
        return claim;
    }

    // A relay's hosted service, with its services and the pump that moves the clock on, stopped together.
    private sealed class RunningRelay(ServiceProvider services, IHostedService service, ClockPump pump) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await service.StopAsync(CancellationToken.None);
            await pump.DisposeAsync();
            await services.DisposeAsync();
        }
    }

    // Reads the gauges of one meter factory, apart from every other test's.
    private sealed class Gauges : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly List<(string Name, double Value, Dictionary<string, object?> Tags)> _observed = [];

        public Gauges(IMeterFactory meterFactory)
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meterFactory))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
            {
                Dictionary<string, object?> captured = new(StringComparer.Ordinal);
                foreach (var tag in tags)
                {
                    captured[tag.Key] = tag.Value;
                }

                _observed.Add((instrument.Name, value, captured));
            });
            _listener.Start();
        }

        public IReadOnlyList<(double Value, Dictionary<string, object?> Tags)> Observe(string name)
        {
            _observed.Clear();
            _listener.RecordObservableInstruments();
            return [.. _observed.Where(entry => entry.Name == name).Select(entry => (entry.Value, entry.Tags))];
        }

        public void Dispose() => _listener.Dispose();
    }
}
