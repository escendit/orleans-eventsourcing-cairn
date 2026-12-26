// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using Concurrently = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceConcurrently.M20261221130000CreateSalesOrderJournal;
using InTransaction = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceInTransaction.M20261221130000CreateRelayedSalesOrderJournal;
using Locked = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceLocked.M20261221130000CreateSalesOrderJournal;
using LockedConcurrently = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceLockedConcurrently.M20261221130000CreateSalesOrderJournal;
using Uncatalogued = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelaySourceUncatalogued.M20261221130000RelaySalesOrder;

/// <summary>
/// Runs an application's migrations that call <c>Create.RelaySource</c> and <c>Delete.RelaySource</c> on PostgreSQL,
/// after Cairn's own (ADR 0009), in a transaction and outside one.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class RelaySourceTests(PostgreSqlContainerFixture postgres)
{
    private const long TableVersion = 20261221130000;

    private const string LatestVersion = "SELECT max(\"Version\") FROM public.\"VersionInfo\"";

    private const string TransactionIdColumn =
        """
        SELECT data_type || ':' || is_nullable || ':' || column_default FROM information_schema.columns
        WHERE table_schema = 'journals' AND table_name = 'sales_order' AND column_name = 'transaction_id'
        """;

    // The index's definition and whether it's valid, or null when there's none.
    private const string RelayIndex =
        """
        SELECT pg_get_indexdef(index.indexrelid) || ' ' || index.indisvalid::text
        FROM pg_catalog.pg_index AS index
        WHERE index.indexrelid = to_regclass('journals.sales_order_relay_idx')
        """;

    private const string ValidRelayIndex =
        "CREATE INDEX sales_order_relay_idx ON journals.sales_order USING btree (transaction_id, \"position\") true";

    private const string RelayIndexOid = "SELECT to_regclass('journals.sales_order_relay_idx')::oid";

    private const string FileNode = "SELECT relfilenode FROM pg_catalog.pg_class WHERE oid = to_regclass('journals.sales_order')";

    private const string InsertSalesOrder =
        """
        INSERT INTO journals.sales_order
            (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                authtype, authid, occurred_at, raised_at)
        VALUES (
            'org-01', $1, $2, $3, '/sales/order', 'com.example.sales.order.placed.v1', 'application/json',
            '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z', '2027-01-15T09:30:00Z')
        """;

    private const string InsertCheckpoint =
        """
        INSERT INTO relays.checkpoints (relay, aggregate_type, transaction_id, position)
        VALUES ('sales-to-broker', $1, '1'::xid8, 1)
        """;

    private const string ValidColumn = "xid8:NO:pg_current_xact_id()";

    // An event trigger that records each DDL statement with the lock timeout it ran under.
    private const string RecordDdl =
        """
        CREATE TABLE public.ddl_log (n serial, statement text, lock_timeout text);
        CREATE FUNCTION public.record_ddl() RETURNS event_trigger LANGUAGE plpgsql AS $$
        BEGIN
            INSERT INTO public.ddl_log (statement, lock_timeout)
            VALUES (current_query(), current_setting('lock_timeout'));
        END $$;
        CREATE EVENT TRIGGER record_ddl ON ddl_command_start EXECUTE FUNCTION public.record_ddl();
        """;

    // Each recorded statement up to the table's schema, with its lock timeout, one a line.
    private const string DdlLog =
        """
        SELECT string_agg(split_part(statement, ' journals', 1) || ' | ' || lock_timeout, E'\n' ORDER BY n)
        FROM public.ddl_log
        """;

    // Whether a backend of this database waits for a lock in a DROP INDEX CONCURRENTLY.
    private const string DropIndexWaits =
        """
        SELECT 1 FROM pg_catalog.pg_stat_activity
        WHERE datname = current_database() AND query LIKE 'DROP INDEX CONCURRENTLY%' AND wait_event_type = 'Lock'
        """;

    private static readonly string InTransactionApplication = typeof(InTransaction).Namespace!;

    private static readonly string ConcurrentApplication = typeof(Concurrently).Namespace!;

    private static readonly string LockedApplication = typeof(Locked).Namespace!;

    private static readonly string LockedConcurrentApplication = typeof(LockedConcurrently).Namespace!;

    /// <summary>
    /// Opting a journal table in, in the migration that creates it and in its transaction, gives it the column and a
    /// valid index, and each append the id of the transaction that wrote it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNewJournalTableWhenOptingInInItsMigrationThenAddsTheColumnAndTheIndex()
    {
        const string append =
            """
            WITH appended AS (
                INSERT INTO journals.sales_order
                    (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                        authtype, authid, occurred_at, raised_at)
                VALUES (
                    'org-01', 'order-01', 1, gen_random_uuid(), '/sales/order', 'com.example.sales.order.placed.v1',
                    'application/json', '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z',
                    '2027-01-15T09:30:00Z')
                RETURNING transaction_id)
            SELECT transaction_id = pg_current_xact_id() FROM appended
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_source_new", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateApplicationUp(InTransactionApplication);

        Assert.Equal(ValidColumn, await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
        Assert.True(await database.ScalarAsync<bool>(append, cancellationToken));
    }

    /// <summary>
    /// Opting a journal table with events in, outside a transaction, doesn't rewrite it, builds the index concurrently,
    /// and keeps the events in <c>position</c> order, before every later append: a relay reads them from the first.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventsWhenOptingInConcurrentlyThenKeepsThemInPositionOrderBeforeLaterAppends()
    {
        const string order =
            """
            SELECT string_agg(aggregate_id || '/' || version, ',' ORDER BY transaction_id, position)
            FROM journals.sales_order
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_rows", cancellationToken);
        await InsertAsync(database, "order-02", 1, 1, cancellationToken);
        await InsertAsync(database, "order-01", 1, 2, cancellationToken);
        await InsertAsync(database, "order-02", 2, 3, cancellationToken);
        var fileNode = await database.ScalarAsync<uint>(FileNode, cancellationToken);

        database.MigrateApplicationUp(ConcurrentApplication);
        await InsertAsync(database, "order-01", 2, 4, cancellationToken);

        Assert.Equal(fileNode, await database.ScalarAsync<uint>(FileNode, cancellationToken));
        Assert.Equal(ValidColumn, await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
        const string earlierTransactions =
            "SELECT count(DISTINCT transaction_id) FROM journals.sales_order WHERE position <= 3";
        Assert.Equal(1L, await database.ScalarAsync<long>(earlierTransactions, cancellationToken));
        Assert.Equal(
            "order-02/1,order-01/1,order-02/2,order-01/2",
            await database.ScalarAsync<string>(order, cancellationToken));
    }

    /// <summary>
    /// Opting in outside a transaction adds the column under the lock timeout, then resets it and builds the index
    /// concurrently, so the build waits for the transactions already running on the table instead of failing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigrationOutsideATransactionWhenOptingInThenResetsTheLockTimeoutAndBuildsConcurrently()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_lock_timeout", cancellationToken);
        await database.ScalarAsync<object>(RecordDdl, cancellationToken);

        database.MigrateApplicationUp(ConcurrentApplication);

        Assert.Equal(
            """
            ALTER TABLE | 5s
            CREATE INDEX CONCURRENTLY IF NOT EXISTS "sales_order_relay_idx" ON | 0
            """.ReplaceLineEndings("\n"),
            await database.ScalarAsync<string>(DdlLog, cancellationToken));
    }

    /// <summary>
    /// A runner that holds one transaction for the whole session hands it to a migration marked
    /// <see cref="FluentMigrator.TransactionBehavior.None"/> anyway, so opting in builds the index the plain way, in
    /// that transaction, under the lock timeout, instead of failing on a concurrent build.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTransactionPerSessionWhenOptingInOutsideATransactionThenBuildsTheIndexThePlainWay()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_per_session", cancellationToken);
        await database.ScalarAsync<object>(RecordDdl, cancellationToken);

        database.MigrateApplicationUp(
            ConcurrentApplication,
            services => services.Configure<RunnerOptions>(options => options.TransactionPerSession = true));

        Assert.Equal(
            """
            ALTER TABLE | 5s
            CREATE INDEX IF NOT EXISTS "sales_order_relay_idx" ON | 5s
            """.ReplaceLineEndings("\n"),
            await database.ScalarAsync<string>(DdlLog, cancellationToken));
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// A concurrent build that failed leaves an invalid index behind. Opting in again drops it and builds the index
    /// again, instead of skipping it, in a transaction or outside one.
    /// </summary>
    /// <param name="concurrently">Whether the migration runs outside a transaction.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(true, "relay_source_invalid")]
    [InlineData(false, "relay_source_invalid_locked")]
    public async Task GivenInvalidIndexLeftByAFailedBuildWhenOptingInThenBuildsItAgain(bool concurrently, string databaseName)
    {
        var application = concurrently ? ConcurrentApplication : LockedApplication;
        const string failingBuild =
            "CREATE UNIQUE INDEX CONCURRENTLY sales_order_relay_idx ON journals.sales_order (organization)";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync(databaseName, cancellationToken, application);
        await InsertAsync(database, "order-01", 1, 1, cancellationToken);
        await InsertAsync(database, "order-02", 1, 2, cancellationToken);
        var failure = await Assert.ThrowsAsync<PostgresException>(() => database.ScalarAsync<object>(failingBuild, cancellationToken));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.EndsWith(" false", await database.ScalarAsync<string>(RelayIndex, cancellationToken), StringComparison.Ordinal);

        database.MigrateApplicationUp(application);

        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// A table that already has the column and a valid index, from an earlier run that stopped partway, keeps them.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenColumnAndValidIndexWhenOptingInThenKeepsThem()
    {
        const string optedIn =
            """
            ALTER TABLE journals.sales_order ADD COLUMN transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id();
            CREATE INDEX sales_order_relay_idx ON journals.sales_order (transaction_id, position);
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_again", cancellationToken);
        await database.ScalarAsync<object>(optedIn, cancellationToken);
        var oid = await database.ScalarAsync<uint>(RelayIndexOid, cancellationToken);

        database.MigrateApplicationUp(ConcurrentApplication);

        Assert.Equal(oid, await database.ScalarAsync<uint>(RelayIndexOid, cancellationToken));
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// A transaction that holds a lock on the journal table doesn't make the migration wait for it: it fails after the
    /// lock timeout, and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLockedJournalTableWhenOptingInThenFailsAfterTheLockTimeoutAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_locked", cancellationToken, LockedApplication);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("LOCK TABLE journals.sales_order IN ACCESS SHARE MODE", connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(LockedApplication));

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, FindError<PostgresException>(exception).SqlState);
        await transaction.RollbackAsync(cancellationToken);
        Assert.Equal(TableVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
    }

    /// <summary>
    /// Opting in an aggregate type that has no journal table fails, names the helper that creates it, and changes
    /// nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUncataloguedAggregateTypeWhenOptingInThenFailsNamingCreateJournalTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_source_uncatalogued", cancellationToken);
        database.MigrateCairnUp();

        var exception = Assert.ThrowsAny<Exception>(() =>
            database.MigrateApplicationUp(typeof(Uncatalogued).Namespace!));

        Assert.Contains(
            "Create.JournalTable(\"sales.order\")",
            FindError<InvalidOperationException>(exception).Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A catalog row that names another table, or a catalogued table that's gone, stops the migration, which changes
    /// nothing.
    /// </summary>
    /// <param name="breakCatalog">The statement that breaks the catalog.</param>
    /// <param name="expected">A part of the message.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(
        "UPDATE journals.aggregates SET table_name = 'sales_orders' WHERE aggregate_type = 'sales.order'",
        "catalogued with the table 'sales_orders'",
        "relay_source_other_table")]
    [InlineData("DROP TABLE journals.sales_order", "doesn't exist", "relay_source_missing_table")]
    public async Task GivenBrokenCatalogWhenOptingInThenFailsAndChangesNothing(
        string breakCatalog,
        string expected,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync(databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakCatalog, cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(ConcurrentApplication));

        Assert.Contains(expected, FindError<InvalidOperationException>(exception).Message, StringComparison.Ordinal);
        Assert.Equal(TableVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// A relation that takes the index's name, other than an index on the journal table, stops the migration, which
    /// names it and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTakenIndexNameWhenOptingInThenFailsNamingItAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_taken", cancellationToken);
        await database.ScalarAsync<object>("CREATE TABLE journals.sales_order_relay_idx (id integer)", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(ConcurrentApplication));

        Assert.Contains(
            "journals.sales_order_relay_idx",
            FindError<InvalidOperationException>(exception).Message,
            StringComparison.Ordinal);
        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
    }

    /// <summary>
    /// Opting out, outside a transaction, drops the column and the index, and the checkpoints of that aggregate type
    /// only, and keeps the events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelaySourceWhenOptingOutConcurrentlyThenDropsTheColumnTheIndexAndItsCheckpoints()
    {
        const string checkpoints = "SELECT string_agg(aggregate_type, ',' ORDER BY aggregate_type) FROM relays.checkpoints";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_down", cancellationToken);
        database.MigrateApplicationUp(ConcurrentApplication);
        await InsertAsync(database, "order-01", 1, 1, cancellationToken);
        await database.ScalarAsync<object>(InsertCheckpoint, cancellationToken, "sales.order");
        await database.ScalarAsync<object>(InsertCheckpoint, cancellationToken, "sales.invoice");

        database.MigrateApplicationDown(ConcurrentApplication, TableVersion);

        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken));
        Assert.Equal("sales.invoice", await database.ScalarAsync<string>(checkpoints, cancellationToken));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.sales_order", cancellationToken));
    }

    /// <summary>
    /// Opting out outside a transaction drops the index concurrently, which waits for the transactions already
    /// running on the table past the lock timeout, as a concurrent build does, and finishes once they're done.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRunningTransactionWhenOptingOutConcurrentlyThenWaitsForItPastTheLockTimeout()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync(
            "relay_source_down_waits",
            cancellationToken,
            LockedConcurrentApplication);
        database.MigrateApplicationUp(LockedConcurrentApplication);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("LOCK TABLE journals.sales_order IN ACCESS SHARE MODE", connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var optOut = Task.Run(
            () => database.MigrateApplicationDown(LockedConcurrentApplication, TableVersion),
            cancellationToken);
        while (!await database.ExistsAsync(DropIndexWaits, cancellationToken))
        {
            Assert.False(optOut.IsCompleted, "The opt-out finished without waiting for the running transaction.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }

        // Five times the lock timeout.
        await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken);
        Assert.False(optOut.IsCompleted, "The index drop gave up on the lock timeout.");
        Assert.True(await database.ExistsAsync(DropIndexWaits, cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        await optOut.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);

        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// Opting out outside a transaction drops the column under the lock timeout: on a table another transaction holds
    /// a lock on, it fails after the timeout, and keeps the column and the aggregate type's checkpoints.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLockedJournalTableWhenOptingOutConcurrentlyThenFailsAfterTheLockTimeoutAndKeepsTheColumn()
    {
        const string checkpoints = "SELECT count(*) FROM relays.checkpoints WHERE aggregate_type = 'sales.order'";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync(
            "relay_source_down_locked_column",
            cancellationToken,
            LockedConcurrentApplication);
        database.MigrateApplicationUp(LockedConcurrentApplication);
        await database.ScalarAsync<object>(InsertCheckpoint, cancellationToken, "sales.order");

        // Without the index, the concurrent drop has nothing to wait for, so the column is what meets the lock.
        await database.ScalarAsync<object>("DROP INDEX journals.sales_order_relay_idx", cancellationToken);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("LOCK TABLE journals.sales_order IN ACCESS SHARE MODE", connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        // Bounded, so a column drop that waited for the lock would fail the test rather than hang it.
        var optOut = Task.Run(
            () => database.MigrateApplicationDown(LockedConcurrentApplication, TableVersion),
            cancellationToken);
        var exception = await Assert.ThrowsAnyAsync<Exception>(() =>
            optOut.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken));

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, FindError<PostgresException>(exception).SqlState);
        await transaction.RollbackAsync(cancellationToken);
        Assert.Equal(ValidColumn, await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Equal(1L, await database.ScalarAsync<long>(checkpoints, cancellationToken));
    }

    /// <summary>
    /// Opting out in a transaction drops the column and the index too.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelaySourceWhenOptingOutInATransactionThenDropsTheColumnAndTheIndex()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_down_locked", cancellationToken, LockedApplication);
        database.MigrateApplicationUp(LockedApplication);
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));

        database.MigrateApplicationDown(LockedApplication, TableVersion);

        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// Opting out before Cairn's migrations created the <c>relays</c> schema drops the column and the index all the
    /// same: there are no checkpoints to drop.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoRelaysSchemaWhenOptingOutThenDropsTheColumnAndTheIndex()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_source_no_schema", cancellationToken);
        database.MigrateCairnUp(20261223131742);
        database.MigrateApplicationUp(ConcurrentApplication, TableVersion);
        database.MigrateApplicationUp(ConcurrentApplication);

        database.MigrateApplicationDown(ConcurrentApplication, TableVersion);

        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    /// <summary>
    /// Opting in again after opting out adds the column and builds the index again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOptedOutJournalTableWhenOptingInAgainThenAddsTheColumnAndTheIndexAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateJournalTableAsync("relay_source_up_again", cancellationToken);
        database.MigrateApplicationUp(ConcurrentApplication);
        database.MigrateApplicationDown(ConcurrentApplication, TableVersion);

        database.MigrateApplicationUp(ConcurrentApplication);

        Assert.Equal(ValidColumn, await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken));
        Assert.Equal(ValidRelayIndex, await database.ScalarAsync<string>(RelayIndex, cancellationToken));
    }

    private static T FindError<T>(Exception exception)
        where T : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is T found)
            {
                return found;
            }
        }

        throw new Xunit.Sdk.XunitException($"No {typeof(T).Name} in: {exception}");
    }

    private static async Task InsertAsync(
        JournalDatabase database,
        string aggregateId,
        int version,
        int id,
        CancellationToken cancellationToken) =>
        await database.ScalarAsync<object>(
            InsertSalesOrder,
            cancellationToken,
            aggregateId,
            version,
            new Guid(id, 0, 0, new byte[8]));

    // Cairn's migrations, and the application's journal table of sales.order, not relayed yet.
    private async Task<JournalDatabase> CreateJournalTableAsync(
        string name,
        CancellationToken cancellationToken,
        string? application = null)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(application ?? ConcurrentApplication, TableVersion);
        return database;
    }
}
