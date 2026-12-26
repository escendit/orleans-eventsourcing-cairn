// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAddedLater;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Xunit;
using M20261221130200RelaySalesInvoice = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceInvoice.M20261221130200RelaySalesInvoice;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;

/// <summary>
/// Tests what's the transaction horizon's own, beyond the strategy contract: the rule the append path keeps so each
/// stream stays in order, the aggregate types it reads, and its startup checks.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class TransactionHorizonStrategyTests(PostgreSqlContainerFixture postgres)
{
    private const string Relay = "orders-to-streams";

    // Counts the relay's advisory locks held in this test's database, by any session.
    private const string HeldLocks =
        """
        SELECT count(*) FROM pg_catalog.pg_locks
        WHERE locktype = 'advisory' AND classid = 1128352082 AND database = (
            SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database())
        """;

    /// <summary>
    /// The hazard the append path avoids (ADR 0007): a transaction that takes its id before its guarded insert, here
    /// with <c>pg_current_xact_id()</c>, sorts before the version it appends after, so the horizon would relay that
    /// stream out of version order. The next test shows the journal's append path never does this.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendThatTakesItsIdBeforeItsGuardWhenRelayingThenItsStreamIsOutOfOrder()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_hazard", cancellationToken);
        await using (var early = await PendingAppend.BeginAsync(journal.Database.DataSource, cancellationToken))
        {
            await early.ExecuteAsync("SELECT pg_current_xact_id()", cancellationToken);
            await journal.AppendAsync("sales.order", "order-01", 1, 1, cancellationToken);
            await RelayJournal.InsertAsync(early, "order-01", 2, 2, cancellationToken);
            await early.CommitAsync(cancellationToken);
        }

        await using var claim = await journal.CreateStrategy(Relay).TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken);
        Assert.NotNull(claim);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);
        var relayed = (await reader.ReadEventsAsync(2)).SelectMany(batch => batch.Events);

        Assert.Equal([2, 1], relayed.Select(relayedEvent => relayedEvent.AggregateVersion));
    }

    /// <summary>
    /// The journal's append path keeps the rule: everything it sends in an append's transaction is the guarded insert
    /// of an event, so the transaction takes its id only once its guard has seen the previous version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalStoreWhenAppendingThenTheTransactionSendsOnlyGuardedInserts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_append_path", cancellationToken);
        var database = new NpgsqlConnectionStringBuilder(journal.Database.ConnectionString).Database;
        List<Activity> spans = [];

        using (var tracing = Sdk.CreateTracerProviderBuilder().AddNpgsql().AddInMemoryExporter(spans).Build())
        {
            await journal.Store.AppendAsync(
                new JournalStreamId("sales.order", "org-01", "order-01"),
                0,
                [RelayJournal.CreateEvent(1), RelayJournal.CreateEvent(2)],
                cancellationToken);
            tracing.ForceFlush();
        }

        // Other tests share the process: only the queries on this test's database are this test's.
        var statements = spans
            .Where(span => Equals(span.GetTagItem("db.namespace"), database))
            .Select(span => (span.GetTagItem("db.query.text") ?? span.GetTagItem("db.statement")) as string)
            .ToList();
        Assert.NotEmpty(statements);
        Assert.All(statements, statement =>
        {
            Assert.NotNull(statement);
            Assert.All(
                statement.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                part =>
                {
                    Assert.StartsWith("INSERT INTO journals.\"sales_order\"", part, StringComparison.Ordinal);
                    Assert.Contains("WHERE $3 = 1 OR EXISTS", part, StringComparison.Ordinal);
                });
        });
    }

    /// <summary>
    /// By default, the relay reads every catalogued aggregate type, one partition each; listed aggregate types limit
    /// it to them.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenListedAggregateTypesWhenListingPartitionsThenOnlyTheyAreRelayed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_filter", cancellationToken);

        var every = await journal.CreateStrategy(Relay).GetPartitionsAsync(Relay, cancellationToken);
        var listed = await journal.CreateStrategy(Relay, options => options.AggregateTypes = ["sales.order"])
            .GetPartitionsAsync(Relay, cancellationToken);

        Assert.Equal(["sales.invoice", "sales.order"], every.Select(partition => partition.Name));
        Assert.Equal(["sales.order"], listed.Select(partition => partition.Name));
    }

    /// <summary>
    /// An aggregate type catalogued and opted in after the relay started is a partition the next time the relay lists
    /// them.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAggregateTypeAddedLaterWhenListingPartitionsAgainThenItIsFound()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "horizon_new_type", cancellationToken);
        database.MigrateCairnUp();
        var sales = typeof(M20261221130000CreateRelayedSalesOrderJournal).Namespace!;
        database.MigrateApplicationUp(sales, 20261221130000);
        await using var services = CreateServices(database.DataSource);
        var strategy = services.GetRequiredKeyedService<IJournalRelayStrategy>(Relay);
        var before = await strategy.GetPartitionsAsync(Relay, cancellationToken);

        database.MigrateApplicationUp(sales);

        Assert.Equal(["sales.order"], before.Select(partition => partition.Name));
        Assert.Equal(
            ["sales.invoice", "sales.order"],
            (await strategy.GetPartitionsAsync(Relay, cancellationToken)).Select(partition => partition.Name));
    }

    /// <summary>
    /// A journal table without the relay's column isn't relayed, whether every aggregate type is relayed or it's
    /// listed: the startup checks report a listed one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTableWithoutTheRelayColumnWhenListingPartitionsThenItIsNotRelayed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_not_opted_in", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "ALTER TABLE journals.sales_invoice DROP COLUMN transaction_id",
            cancellationToken);

        var every = await journal.CreateStrategy(Relay).GetPartitionsAsync(Relay, cancellationToken);
        var listed = await journal.CreateStrategy(Relay, options => options.AggregateTypes = ["sales.invoice", "sales.order"])
            .GetPartitionsAsync(Relay, cancellationToken);

        Assert.Equal(["sales.order"], every.Select(partition => partition.Name));
        Assert.Equal(["sales.order"], listed.Select(partition => partition.Name));
    }

    /// <summary>
    /// An aggregate type opted in with <c>Create.RelaySource</c> after the relay started is a partition the next time
    /// the relay lists them, and its claim reads it from its first event, appended before it was opted in.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAggregateTypeOptedInLaterWhenListingPartitionsAgainThenItIsReadFromItsFirstEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_opted_in_later", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            "ALTER TABLE journals.sales_invoice DROP COLUMN transaction_id",
            cancellationToken);
        await journal.AppendAsync("sales.invoice", "invoice-01", 1, 1, cancellationToken);
        var strategy = journal.CreateStrategy(Relay);
        var before = await strategy.GetPartitionsAsync(Relay, cancellationToken);

        journal.Database.MigrateApplicationUp(typeof(M20261221130200RelaySalesInvoice).Namespace!);

        Assert.Equal(["sales.order"], before.Select(partition => partition.Name));
        Assert.Equal(
            ["sales.invoice", "sales.order"],
            (await strategy.GetPartitionsAsync(Relay, cancellationToken)).Select(partition => partition.Name));
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.invoice"), cancellationToken);
        Assert.NotNull(claim);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);
        var relayed = (await reader.ReadEventsAsync(1)).SelectMany(batch => batch.Events);
        Assert.Equal([1], relayed.Select(journal.NumberOf));
    }

    /// <summary>
    /// The horizon says a batch has more after it while more committed events follow it (ADR 0010), even when the
    /// events are an exact multiple of the batch size, whose last batch is full: it reads one row more than it yields,
    /// and reads that row again with the next batch, so every event is read once, in order.
    /// </summary>
    /// <param name="events">How many events, read 2 at a time.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task GivenEventsWhenReadingThenEveryBatchButTheLastHasMore(int events)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, $"horizon_has_more_{events}", cancellationToken);
        for (var number = 1; number <= events; number++)
        {
            await journal.AppendAsync("sales.order", "order-01", number, number, cancellationToken);
        }

        var strategy = journal.CreateStrategy(Relay);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken);
        Assert.NotNull(claim);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);
        var batches = await reader.ReadEventsAsync(events);

        Assert.Equal([true, false], batches.Select(batch => batch.HasMore));
        Assert.Equal(
            Enumerable.Range(1, events),
            batches.SelectMany(batch => batch.Events).Select(journal.NumberOf));
        Assert.True(await reader.FindsNothingAsync());
    }

    /// <summary>
    /// At the smallest batch size, each read fetches two rows and yields one: every batch but the last has more after
    /// it, and every event is still read once, in order (ADR 0010).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBatchSizeOfOneWhenReadingThenEveryBatchButTheLastHasMore()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_has_more_one", cancellationToken);
        for (var number = 1; number <= 3; number++)
        {
            await journal.AppendAsync("sales.order", "order-01", number, number, cancellationToken);
        }

        var strategy = journal.CreateStrategy(Relay, horizon => horizon.BatchSize = 1);
        await using var claim = await strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken);
        Assert.NotNull(claim);
        await using var reader = new ClaimReader(journal, claim, cancellationToken);
        var batches = await reader.ReadEventsAsync(3);

        Assert.Equal([true, true, false], batches.Select(batch => batch.HasMore));
        Assert.Equal([1, 2, 3], batches.SelectMany(batch => batch.Events).Select(journal.NumberOf));
        Assert.True(await reader.FindsNothingAsync());
    }

    /// <summary>
    /// With everything in place, the startup checks find nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedJournalWhenValidatingThenFindsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_valid", cancellationToken);

        Assert.Empty(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));
    }

    /// <summary>
    /// A schema older than the relay needs, such as without the <c>relays</c> schema, is an error that names the
    /// version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOlderSchemaWhenValidatingThenFindsAnErrorNamingTheVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_old_schema", cancellationToken);
        journal.Database.MigrateCairnDown(20261223131742);

        var finding = Assert.Single(await journal.CreateStrategy(Relay).ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Null(finding.AggregateType);
        Assert.Contains("20261224100000", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A listed aggregate type that isn't catalogued is an error that names it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUncataloguedListedTypeWhenValidatingThenFindsAnErrorNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_uncatalogued", cancellationToken);
        var strategy = journal.CreateStrategy(Relay, options => options.AggregateTypes = ["sales.order", "sales.refund"]);

        var finding = Assert.Single(await strategy.ValidateAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Equal("sales.refund", finding.AggregateType);
    }

    /// <summary>
    /// Two aggregate types whose lock keys collide for the relay can't be claimed apart: the startup checks find an
    /// error naming both, and listing the partitions fails rather than let one of them starve.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCollidingLockKeysWhenValidatingAndListingThenRefusesThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_collision", cancellationToken);
        var (first, second) = FindCollidingPair(Relay);
        foreach (var aggregateType in new[] { first, second })
        {
            await journal.Database.ScalarAsync<object>(
                "INSERT INTO journals.aggregates (aggregate_type, table_name) VALUES ($1, $2)",
                cancellationToken,
                aggregateType,
                aggregateType.Replace('.', '_'));
        }

        // The two types are catalogued without journal tables, which the startup checks report too.
        var strategy = journal.CreateStrategy(Relay);
        var finding = Assert.Single(
            await strategy.ValidateAsync(Relay, cancellationToken),
            finding => finding.AggregateType is null);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => strategy.GetPartitionsAsync(Relay, cancellationToken));

        Assert.Equal(RelayFindingSeverity.Error, finding.Severity);
        Assert.Contains($"'{first}', '{second}'", finding.Message, StringComparison.Ordinal);
        Assert.Contains($"'{first}', '{second}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A lock check that fails while its connection stays open, here because the relay's role can't read
    /// <c>pg_locks</c>, loses the claim; disposing the claim still releases its lock, rather than leave it held by a
    /// pooled connection, which a pool that doesn't reset on close never releases.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLockCheckFailsOnOpenConnectionWhenDisposingLostClaimThenItReleasesTheLock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_lost_unlock", cancellationToken);
        var claim = await journal.CreateStrategy(Relay).TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken);
        Assert.NotNull(claim);
        var signalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = claim.Lost.Register(() => signalled.TrySetResult());

        await journal.Database.ScalarAsync<object>("REVOKE SELECT ON pg_catalog.pg_locks FROM PUBLIC", cancellationToken);
        await journal.LetClaimsNoticeAsync(cancellationToken);
        await signalled.Task.WaitAsync(cancellationToken);
        await claim.DisposeAsync();

        Assert.Equal(0L, await journal.Database.ScalarAsync<long>(HeldLocks, cancellationToken));
    }

    /// <summary>
    /// A claim whose checkpoint can't be read after its lock is taken, here because the relay's role can't read
    /// <c>relays.checkpoints</c>, fails, and releases the lock it took, rather than leave it held by a pooled
    /// connection.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCheckpointUnreadableWhenClaimingThenItFailsAndReleasesTheLock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journal = await RelayJournal.CreateAsync(postgres, "horizon_claim_unlock", cancellationToken);
        await journal.Database.ScalarAsync<object>(
            $"REVOKE SELECT ON relays.checkpoints FROM {RelayAll.Role}",
            cancellationToken);
        var strategy = journal.CreateStrategy(Relay);

        await Assert.ThrowsAsync<PostgresException>(
            () => strategy.TryClaimAsync(Relay, new RelayPartition("sales.order"), cancellationToken));

        Assert.Equal(0L, await journal.Database.ScalarAsync<long>(HeldLocks, cancellationToken));
    }

    // The relay's lock key, as documented: FNV-1a over the UTF-8 bytes of the relay, a NUL, and the aggregate type.
    private static int LockKey(string relay, string aggregateType)
    {
        var hash = 2166136261;
        foreach (var value in System.Text.Encoding.UTF8.GetBytes($"{relay}\0{aggregateType}"))
        {
            hash = unchecked((hash ^ value) * 16777619);
        }

        return unchecked((int)hash);
    }

    // Searches deterministic names until two collide: with 32-bit keys, one in about 2^16 names.
    private static (string First, string Second) FindCollidingPair(string relay)
    {
        Dictionary<int, string> seen = [];
        for (var i = 0; ; i++)
        {
            var aggregateType = $"sales.type{i}";
            if (seen.TryGetValue(LockKey(relay, aggregateType), out var other))
            {
                return string.CompareOrdinal(other, aggregateType) < 0 ? (other, aggregateType) : (aggregateType, other);
            }

            seen[LockKey(relay, aggregateType)] = aggregateType;
        }
    }

    private static ServiceProvider CreateServices(NpgsqlDataSource dataSource) =>
        new ServiceCollection()
            .AddKeyedSingleton("relay-db", dataSource)
            .AddCairnRelay(Relay, relay => relay
                .WithPublisher(_ => new NothingPublisher())
                .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()))
            .BuildServiceProvider();

    private sealed class NothingPublisher : IJournalEventPublisher
    {
        public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
