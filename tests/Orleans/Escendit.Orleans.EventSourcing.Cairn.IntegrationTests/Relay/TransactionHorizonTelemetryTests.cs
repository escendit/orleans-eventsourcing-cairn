// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;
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
