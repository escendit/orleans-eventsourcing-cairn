// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Npgsql;
using Xunit;

/// <summary>
/// Runs Cairn's migration that adds <c>transaction_id</c> to every journal table, and creates the <c>relays</c>
/// schema with its checkpoints (ADR 0007), up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261224100000AddRelayTransactionIdTests(PostgreSqlContainerFixture postgres)
{
    private const long Version = 20261224100000;

    private const long PreviousVersion = 20261223131742;

    private const string SchemaExists = "SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = 'relays'";

    private const string LatestVersion = "SELECT max(version) FROM public.cairn_version_info";

    private const string InsertSalesOrder =
        """
        INSERT INTO journals.sales_order
            (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                authtype, authid, occurred_at, raised_at)
        VALUES (
            'org-01', $1, $2, $3, '/sales/order', 'com.example.sales.order.placed.v1', 'application/json',
            '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z', '2027-01-15T09:30:00Z')
        """;

    // Every column but the table's own constraints' names: name, type, nullability, default.
    private const string Columns =
        """
        SELECT string_agg(
            column_name || ':' || data_type || ':' || is_nullable || ':'
                || coalesce(replace(column_default, $1, '<table>'), ''),
            ',' ORDER BY ordinal_position)
        FROM information_schema.columns
        WHERE table_schema = 'journals' AND table_name = $1
        """;

    private const string TransactionIdColumn =
        """
        SELECT data_type || ':' || is_nullable || ':' || column_default FROM information_schema.columns
        WHERE table_schema = 'journals' AND table_name = $1 AND column_name = 'transaction_id'
        """;

    private const string FileNode = "SELECT relfilenode FROM pg_catalog.pg_class WHERE oid = to_regclass($1)";

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// Migrating an empty database up creates the <c>relays</c> schema, and its checkpoint table, with the shape of
    /// ADR 0007.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpThenCreatesTheCheckpoints()
    {
        const string checkpoints =
            """
            SELECT string_agg(column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY ordinal_position)
            FROM information_schema.columns
            WHERE table_schema = 'relays' AND table_name = 'checkpoints'
            """;
        const string primaryKey =
            """
            SELECT conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint
            WHERE conrelid = 'relays.checkpoints'::regclass AND contype = 'p'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_column_up", cancellationToken);

        database.MigrateCairnUp(Version);

        Assert.Equal(
            "relay:text:NO,aggregate_type:text:NO,transaction_id:xid8:NO,position:bigint:NO,"
            + "updated_at:timestamp with time zone:NO",
            await database.ScalarAsync<string>(checkpoints, cancellationToken));
        Assert.Equal(
            "checkpoints_pkey PRIMARY KEY (relay, aggregate_type)",
            await database.ScalarAsync<string>(primaryKey, cancellationToken));
        Assert.Equal(Version, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// Every catalogued journal table gets <c>transaction_id xid8 NOT NULL DEFAULT pg_current_xact_id()</c>.
    /// </summary>
    /// <param name="tableName">The journal table.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("sales_order", "relay_column_order")]
    [InlineData("sales_invoice", "relay_column_invoice")]
    public async Task GivenJournalTablesWhenMigratingUpThenAddsTheTransactionIdToEach(
        string tableName,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync(databaseName, cancellationToken);

        database.MigrateCairnUp(Version);

        Assert.Equal(
            "xid8:NO:pg_current_xact_id()",
            await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken, tableName));
    }

    /// <summary>
    /// The column is added without rewriting a table that holds events: each row of version 1 reads as the migration's
    /// own transaction id, so the rows stay in <c>position</c> order and sort before every later append.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventsWhenMigratingUpThenKeepsThemInPositionOrderBeforeLaterAppends()
    {
        const string order =
            """
            SELECT string_agg(aggregate_id || '/' || version, ',' ORDER BY transaction_id, position)
            FROM journals.sales_order
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_column_rows", cancellationToken);
        await InsertAsync(database, "order-02", 1, 1, cancellationToken);
        await InsertAsync(database, "order-01", 1, 2, cancellationToken);
        await InsertAsync(database, "order-02", 2, 3, cancellationToken);
        var fileNode = await database.ScalarAsync<uint>(FileNode, cancellationToken, "journals.sales_order");

        database.MigrateCairnUp(Version);
        await InsertAsync(database, "order-01", 2, 4, cancellationToken);

        Assert.Equal(fileNode, await database.ScalarAsync<uint>(FileNode, cancellationToken, "journals.sales_order"));
        const string versionOneTransactions =
            "SELECT count(DISTINCT transaction_id) FROM journals.sales_order WHERE position <= 3";
        Assert.Equal(1L, await database.ScalarAsync<long>(versionOneTransactions, cancellationToken));
        Assert.Equal(
            "order-02/1,order-01/1,order-02/2,order-01/2",
            await database.ScalarAsync<string>(order, cancellationToken));
    }

    /// <summary>
    /// A journal table the migration changed has the same columns, defaults included, as one that
    /// <c>Create.JournalTable</c> creates after it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTablesBeforeAndAfterWhenMigratingUpThenTheyHaveTheSameColumns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var before = await MigrateToPreviousWithJournalTablesAsync("relay_column_before", cancellationToken);
        await using var after = await JournalDatabase.CreateAsync(postgres, "relay_column_after", cancellationToken);
        after.MigrateCairnUp();
        after.MigrateApplicationUp(Applications);

        before.MigrateCairnUp();

        Assert.Equal(
            await after.ScalarAsync<string>(Columns, cancellationToken, "sales_order"),
            await before.ScalarAsync<string>(Columns, cancellationToken, "sales_order"));
    }

    /// <summary>
    /// A transaction that holds a lock on a journal table doesn't make the migration wait for it: the migration fails
    /// after the lock timeout of the options, and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenLockedJournalTableWhenMigratingUpThenFailsAfterTheLockTimeoutAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_column_locked", cancellationToken);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("LOCK TABLE journals.sales_order IN ACCESS SHARE MODE", connection, transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var exception = Assert.ThrowsAny<Exception>(() =>
            database.MigrateCairnUp(Version, options => options.LockTimeout = TimeSpan.FromMilliseconds(100)));

        Assert.Equal(PostgresErrorCodes.LockNotAvailable, FindError<PostgresException>(exception).SqlState);
        await transaction.RollbackAsync(cancellationToken);
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));
    }

    /// <summary>
    /// A <c>relays</c> schema that's already there isn't shared: the migration fails naming it, and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelaysSchemaExistsWhenMigratingUpThenFailsAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_column_taken", cancellationToken);
        await database.ScalarAsync<object>("CREATE SCHEMA relays", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateCairnUp(Version));

        Assert.Contains("relays", FindError<InvalidOperationException>(exception).Message, StringComparison.Ordinal);
        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken, "sales_order"));
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// Migrating down drops the column from every journal table, the checkpoints, and the schema, and keeps the
    /// events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenMigratingDownThenDropsTheColumnAndTheSchemaAndKeepsTheEvents()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_column_down", cancellationToken);
        database.MigrateCairnUp(Version);
        await InsertAsync(database, "order-01", 1, 1, cancellationToken);

        database.MigrateCairnDown(PreviousVersion);

        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken, "sales_order"));
        Assert.Null(await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken, "sales_invoice"));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.sales_order", cancellationToken));
    }

    /// <summary>
    /// Migrating up again after down adds the column and the schema again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenAddsTheColumnAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_column_up_again", cancellationToken);
        database.MigrateCairnUp(Version);
        database.MigrateCairnDown(PreviousVersion);

        database.MigrateCairnUp(Version);

        Assert.True(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.Equal(
            "xid8:NO:pg_current_xact_id()",
            await database.ScalarAsync<string>(TransactionIdColumn, cancellationToken, "sales_order"));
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

    // Cairn at the version before this migration, with the application's journal tables in the shape of version 1.
    // Today's Create.JournalTable adds transaction_id and its index, so they're dropped again, as if the tables had
    // been created before them.
    private async Task<JournalDatabase> MigrateToPreviousWithJournalTablesAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp(PreviousVersion);
        database.MigrateApplicationUp(Applications);
        await JournalVersionOne.StripRelayColumnAsync(database, cancellationToken);
        return database;
    }
}
