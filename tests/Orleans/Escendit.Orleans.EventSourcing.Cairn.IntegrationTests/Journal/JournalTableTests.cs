// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Npgsql;
using Xunit;
using LongNameJournal = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.LongName.M20261221130000CreateLongJournal;

/// <summary>
/// Runs an application's migrations that call <c>Create.JournalTable</c> and <c>Delete.JournalTable</c> on PostgreSQL,
/// after Cairn's own: <c>sales.order</c> granted to a role, and <c>sales.invoice</c> with none.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalTableTests(PostgreSqlContainerFixture postgres)
{
    private const string InsertValues =
        """
        (organization, aggregate_id, version, id, source, type, datacontenttype, data,
            authtype, authid, occurred_at, raised_at)
        VALUES (
            'org-01', 'order-01', $1, $2, '/sales/order', 'com.example.sales.order.placed.v1', 'application/json',
            '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z', '2027-01-15T09:30:00Z')
        """;

    private const string InsertSalesOrder = "INSERT INTO journals.sales_order " + InsertValues;

    private const string InsertSalesInvoice = "INSERT INTO journals.sales_invoice " + InsertValues;

    // Every test application has at most two migrations, with these versions.
    private const long FirstApplicationVersion = 20261221130000;

    private const long SecondApplicationVersion = 20261221130100;

    // Cairn's version before the migration that creates the snapshots schema.
    private const long PreviousCairnVersion = 20261222080453;

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// The journal table has every column of the design, with its type and nullability, in order.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalWhenCreatingAJournalTableThenHasEveryColumn()
    {
        const string columns =
            """
            SELECT string_agg(column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY ordinal_position)
            FROM information_schema.columns
            WHERE table_schema = 'journals' AND table_name = 'sales_order'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_columns", cancellationToken);

        var actual = await database.ScalarAsync<string>(columns, cancellationToken);

        Assert.Equal(
            string.Join(
                ',',
                "organization:text:NO",
                "aggregate_id:text:NO",
                "version:integer:NO",
                "position:bigint:NO",
                "id:uuid:NO",
                "source:text:NO",
                "type:text:NO",
                "datacontenttype:text:NO",
                "dataschema:text:YES",
                "partitionkey:text:YES",
                "data:json:YES",
                "dataref:text:YES",
                "correlationid:uuid:YES",
                "causationid:uuid:YES",
                "traceparent:text:YES",
                "tracestate:text:YES",
                "authtype:text:NO",
                "authid:text:NO",
                "occurred_at:timestamp with time zone:NO",
                "raised_at:timestamp with time zone:NO",
                "recorded_at:timestamp with time zone:NO"),
            actual);
    }

    /// <summary>
    /// The journal table has the primary key, the version check, and the unique constraint on <c>id</c>, under
    /// PostgreSQL's conventional names.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalWhenCreatingAJournalTableThenHasItsConstraints()
    {
        const string constraints =
            """
            SELECT string_agg(conname || ' ' || pg_get_constraintdef(oid), ' | ' ORDER BY contype, conname)
            FROM pg_constraint
            WHERE conrelid = 'journals.sales_order'::regclass AND contype <> 'n'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_constraints", cancellationToken);

        var actual = await database.ScalarAsync<string>(constraints, cancellationToken);

        Assert.Equal(
            "sales_order_version_check CHECK ((version > 0)) | "
            + "sales_order_pkey PRIMARY KEY (organization, aggregate_id, version) | "
            + "sales_order_id_key UNIQUE (id)",
            actual);
    }

    /// <summary>
    /// The journal table has no index but its constraints': the relay's index comes with <c>Create.RelaySource</c>,
    /// only for an aggregate type that's relayed (ADR 0009).
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalWhenCreatingAJournalTableThenHasNoRelayIndex()
    {
        const string indexes =
            """
            SELECT string_agg(indexname, ',' ORDER BY indexname) FROM pg_catalog.pg_indexes
            WHERE schemaname = 'journals' AND tablename = 'sales_order'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_relay_index", cancellationToken);

        Assert.Equal("sales_order_id_key,sales_order_pkey", await database.ScalarAsync<string>(indexes, cancellationToken));
    }

    /// <summary>
    /// A row with version 0 is rejected.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTableWhenInsertingVersionZeroThenRejectsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_version_zero", cancellationToken);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => InsertAsync(database, "sales_order", 0, Uuid(1), cancellationToken));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    /// <summary>
    /// Two rows with the same <c>id</c> are rejected, even in different streams.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTableWhenInsertingADuplicateIdThenRejectsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_duplicate_id", cancellationToken);
        await InsertAsync(database, "sales_order", 1, Uuid(1), cancellationToken);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => InsertAsync(database, "sales_order", 2, Uuid(1), cancellationToken));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
    }

    /// <summary>
    /// <c>position</c> comes from one sequence shared by every journal table, and <c>recorded_at</c> from the
    /// database.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTwoJournalTablesWhenInsertingThenPositionsComeFromOneSequence()
    {
        const string positions =
            """
            SELECT string_agg(position::text, ',' ORDER BY position)
            FROM (
                SELECT position, recorded_at FROM journals.sales_order
                UNION ALL
                SELECT position, recorded_at FROM journals.sales_invoice
            ) AS journal
            WHERE recorded_at IS NOT NULL
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_position", cancellationToken);

        await InsertAsync(database, "sales_order", 1, Uuid(1), cancellationToken);
        await InsertAsync(database, "sales_invoice", 1, Uuid(2), cancellationToken);
        await InsertAsync(database, "sales_order", 2, Uuid(3), cancellationToken);

        Assert.Equal("1,2,3", await database.ScalarAsync<string>(positions, cancellationToken));
    }

    /// <summary>
    /// Each journal table is recorded in the catalog under its aggregate type.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalWhenCreatingJournalTablesThenRecordsThemInTheCatalog()
    {
        const string catalog =
            "SELECT string_agg(aggregate_type || '=' || table_name, ',' ORDER BY aggregate_type) FROM journals.aggregates";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_catalog", cancellationToken);

        var actual = await database.ScalarAsync<string>(catalog, cancellationToken);

        Assert.Equal("sales.invoice=sales_invoice,sales.order=sales_order", actual);
    }

    /// <summary>
    /// The role named in the migration may read and append, and nothing more.
    /// </summary>
    /// <param name="privilege">The privilege.</param>
    /// <param name="expected">Whether the role has it.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("SELECT", true, "journal_table_grant_select")]
    [InlineData("INSERT", true, "journal_table_grant_insert")]
    [InlineData("UPDATE", false, "journal_table_grant_update")]
    [InlineData("DELETE", false, "journal_table_grant_delete")]
    [InlineData("TRUNCATE", false, "journal_table_grant_truncate")]
    [InlineData("REFERENCES", false, "journal_table_grant_references")]
    [InlineData("TRIGGER", false, "journal_table_grant_trigger")]
    public async Task GivenRoleWhenCreatingAJournalTableThenGrantsOnlySelectAndInsert(
        string privilege,
        bool expected,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(databaseName, cancellationToken);

        var actual = await database.ScalarAsync<bool>(
            "SELECT has_table_privilege($1, 'journals.sales_order', $2)",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role,
            privilege);

        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// The role may use the schema and the sequence, and read the catalog, so it can append and the startup
    /// validation can read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenCreatingAJournalTableThenGrantsTheSharedObjects()
    {
        const string shared =
            """
            SELECT has_schema_privilege($1, 'journals', 'USAGE')
               AND has_sequence_privilege($1, 'journals.position', 'USAGE')
               AND has_table_privilege($1, 'journals.aggregates', 'SELECT')
               AND NOT has_table_privilege($1, 'journals.aggregates', 'INSERT')
               AND NOT has_schema_privilege($1, 'journals', 'CREATE')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_grant_shared", cancellationToken);

        var actual = await database.ScalarAsync<bool>(shared, cancellationToken, M20261221130000CreateSalesOrderJournal.Role);

        Assert.True(actual);
    }

    /// <summary>
    /// Acting as the role, Cairn's schema version can be read through <c>journals.schema_version</c>, which
    /// <c>Create.JournalTable</c> grants, though the role has no right on the version table itself.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenCreatingAJournalTableThenTheRoleCanReadTheSchemaVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_schema_version", cancellationToken);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using (var setRole = new NpgsqlCommand($"SET ROLE {M20261221130000CreateSalesOrderJournal.Role}", connection))
        {
            await setRole.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var read = new NpgsqlCommand("SELECT version FROM journals.schema_version", connection);
        var version = await read.ExecuteScalarAsync(cancellationToken);
        await using var readTable = new NpgsqlCommand("SELECT version FROM public.cairn_version_info", connection);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => readTable.ExecuteScalarAsync(cancellationToken));

        Assert.Equal(20261224100000L, version);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    /// <summary>
    /// Acting as the role, an append and a read succeed, and an update is denied.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenAppendingAndUpdatingThenOnlyTheAppendIsAllowed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_as_role", cancellationToken);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using (var setRole = new NpgsqlCommand($"SET ROLE {M20261221130000CreateSalesOrderJournal.Role}", connection))
        {
            await setRole.ExecuteNonQueryAsync(cancellationToken);
        }

        await InsertAsync(connection, "sales_order", 1, Uuid(1), cancellationToken);
        await using var update = new NpgsqlCommand("UPDATE journals.sales_order SET type = 'x'", connection);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync(cancellationToken));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    /// <summary>
    /// With no role, nothing is granted on the table: its access list is the owner's default.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoRoleWhenCreatingAJournalTableThenGrantsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_no_role", cancellationToken);

        var acl = await database.ScalarAsync<string>(
            "SELECT relacl::text FROM pg_class WHERE oid = 'journals.sales_invoice'::regclass",
            cancellationToken);

        Assert.Null(acl);
    }

    /// <summary>
    /// Migrating the application down deletes the journal tables and their catalog rows.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTablesWhenMigratingTheApplicationDownThenDeletesThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_down", cancellationToken);

        database.MigrateApplicationDown(Applications, 0);

        Assert.False(await database.ExistsAsync(
            """
            SELECT 1 FROM information_schema.tables
            WHERE table_schema = 'journals' AND table_type = 'BASE TABLE' AND table_name <> 'aggregates'
            """,
            cancellationToken));
        Assert.False(await database.ExistsAsync("SELECT 1 FROM journals.aggregates", cancellationToken));
    }

    /// <summary>
    /// Migrating the application up again after down creates the journal tables and their catalog rows again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDeletedJournalTablesWhenMigratingTheApplicationUpAgainThenCreatesThemAgain()
    {
        const string tables =
            """
            SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables
            WHERE table_schema = 'journals' AND table_type = 'BASE TABLE'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_up_again", cancellationToken);
        database.MigrateApplicationDown(Applications, 0);

        database.MigrateApplicationUp(Applications);

        Assert.Equal("aggregates,sales_invoice,sales_order", await database.ScalarAsync<string>(tables, cancellationToken));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.aggregates", cancellationToken));
    }

    /// <summary>
    /// Deleting a journal table keeps the role's grants on the shared objects, which other tables still need.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenDeletingTheJournalTableThenKeepsTheSharedGrants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_down_grants", cancellationToken);

        database.MigrateApplicationDown(Applications, 0);

        Assert.True(await database.ScalarAsync<bool>(
            "SELECT has_sequence_privilege($1, 'journals.position', 'USAGE')",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role));
    }

    /// <summary>
    /// Cairn's migrations can't go down while journal tables are left, and change nothing when they try: the
    /// application's migrations go down first.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTablesWhenMigratingCairnDownThenFailsAndKeepsThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("journal_table_cairn_down", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateCairnDown(0));

        var postgres = Assert.IsType<PostgresException>(exception.InnerException ?? exception);
        Assert.Equal(PostgresErrorCodes.DependentObjectsStillExist, postgres.SqlState);
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.aggregates", cancellationToken));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM public.cairn_version_info WHERE version = 20261221120000",
            cancellationToken));
    }

    /// <summary>
    /// A table name at the 49-byte limit keeps its constraint names whole, up to the 63-byte
    /// <c>&lt;table&gt;_version_check</c>, in the journal table and the snapshot table, and goes down again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTableNameAtTheLimitWhenCreatingAndDeletingThenConstraintNamesAreNotTruncated()
    {
        const string constraintNames =
            """
            SELECT string_agg(conname, ',' ORDER BY conname) FROM pg_constraint
            WHERE conrelid = to_regclass('journals.' || $1) AND contype <> 'n'
            """;
        const string snapshotConstraintNames =
            """
            SELECT string_agg(conname, ',' ORDER BY conname) FROM pg_constraint
            WHERE conrelid = to_regclass('snapshots.' || $1) AND contype <> 'n'
            """;
        var longName = typeof(LongNameJournal).Namespace!;
        var tableName = LongNameJournal.AggregateType.Replace('.', '_');
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "journal_table_long_name", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateApplicationUp(longName);

        Assert.Equal(
            $"{tableName}_id_key,{tableName}_pkey,{tableName}_version_check",
            await database.ScalarAsync<string>(constraintNames, cancellationToken, tableName));
        Assert.Equal(
            $"{tableName}_pkey,{tableName}_version_check",
            await database.ScalarAsync<string>(snapshotConstraintNames, cancellationToken, tableName));
        database.MigrateApplicationDown(longName, 0);
        Assert.False(await database.ExistsAsync("SELECT 1 FROM journals.aggregates", cancellationToken));
        Assert.Null(await database.ScalarAsync<string>("SELECT to_regclass('journals.' || $1)::text", cancellationToken, tableName));
        Assert.Null(await database.ScalarAsync<string>("SELECT to_regclass('snapshots.' || $1)::text", cancellationToken, tableName));
    }

    /// <summary>
    /// Creating a journal table whose table or constraint name is already taken in the <c>journals</c> schema fails
    /// with a clear error naming it, whichever is created first, and changes nothing.
    /// </summary>
    /// <param name="firstMigration">The application's first migration; the second, in its namespace, collides.</param>
    /// <param name="second">The aggregate type created second, which collides with the first.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(
        typeof(Applications.Colliding.TableFirst.M20261221130000CreateSalesOrderJournal),
        "sales.order.pkey",
        "journal_table_collide_table")]
    [InlineData(
        typeof(Applications.Colliding.KeyFirst.M20261221130000CreateSalesOrderPkeyJournal),
        "sales.order",
        "journal_table_collide_key")]
    public async Task GivenTakenNameWhenCreatingAJournalTableThenFailsNamingItAndChangesNothing(
        Type firstMigration,
        string second,
        string databaseName)
    {
        const string journal =
            """
            SELECT (SELECT string_agg(aggregate_type, ',' ORDER BY aggregate_type) FROM journals.aggregates)
                || ';' || (SELECT string_agg(relname, ',' ORDER BY relname) FROM pg_class
                    WHERE relnamespace = 'journals'::regnamespace)
            """;
        ArgumentNullException.ThrowIfNull(firstMigration);
        var colliding = firstMigration.Namespace!;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, databaseName, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(colliding, FirstApplicationVersion);
        var before = await database.ScalarAsync<string>(journal, cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(colliding));

        var message = FindCatalogError(exception).Message;
        Assert.Contains($"'{second}'", message, StringComparison.Ordinal);
        Assert.Contains("sales_order_pkey", message, StringComparison.Ordinal);
        Assert.Equal(before, await database.ScalarAsync<string>(journal, cancellationToken));
    }

    /// <summary>
    /// Creating a journal table whose relay index name, <c>&lt;table&gt;_relay_idx</c>, is another aggregate type's
    /// table fails with a clear error naming it, and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTakenRelayIndexNameWhenCreatingAJournalTableThenFailsNamingItAndChangesNothing()
    {
        const string catalog = "SELECT string_agg(aggregate_type, ',' ORDER BY aggregate_type) FROM journals.aggregates";
        var colliding = typeof(Applications.Colliding.RelayIndexFirst.M20261221130000CreateSalesOrderRelayIdxJournal).Namespace!;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "journal_table_collide_relay", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(colliding, FirstApplicationVersion);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(colliding));

        var message = FindCatalogError(exception).Message;
        Assert.Contains("'sales.order'", message, StringComparison.Ordinal);
        Assert.Contains("sales_order_relay_idx", message, StringComparison.Ordinal);
        Assert.Equal("sales.order.relay.idx", await database.ScalarAsync<string>(catalog, cancellationToken));
    }

    /// <summary>
    /// Creating a journal table whose name is another aggregate type's relay index name fails too, although that
    /// index doesn't exist yet: the name stays free for <c>Create.RelaySource</c>.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCataloguedTableWhenCreatingAJournalTableWithItsRelayIndexNameThenFailsAndChangesNothing()
    {
        const string catalog = "SELECT string_agg(aggregate_type, ',' ORDER BY aggregate_type) FROM journals.aggregates";
        var colliding = typeof(Applications.Colliding.RelayIndexSecond.M20261221130000CreateSalesOrderJournal).Namespace!;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "journal_table_collide_relay_second", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(colliding, FirstApplicationVersion);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(colliding));

        var message = FindCatalogError(exception).Message;
        Assert.Contains("'sales.order.relay.idx'", message, StringComparison.Ordinal);
        Assert.Contains("the relay index name of the catalogued table sales_order", message, StringComparison.Ordinal);
        Assert.Equal("sales.order", await database.ScalarAsync<string>(catalog, cancellationToken));
    }

    /// <summary>
    /// Deleting an aggregate type that isn't in the catalog fails, even when its table name is another aggregate
    /// type's, and leaves that table and its catalog row alone.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAliasedAggregateTypeWhenDeletingItsJournalTableThenFailsAndKeepsTheOtherTable()
    {
        var aliased = typeof(Applications.Aliased.M20261221130000CreateSalesOrderJournal).Namespace!;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "journal_table_aliased", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(aliased, FirstApplicationVersion);
        await InsertAsync(database, "sales_order", 1, Uuid(1), cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(aliased));

        Assert.Contains("'sales_order'", FindCatalogError(exception).Message, StringComparison.Ordinal);
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.sales_order", cancellationToken));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM journals.aggregates WHERE aggregate_type = 'sales.order' AND table_name = 'sales_order'",
            cancellationToken));
    }

    /// <summary>
    /// Deleting a journal table fails, and changes nothing, when its catalog row is missing, names another table, or
    /// the table itself is missing.
    /// </summary>
    /// <param name="breakTheJournal">The statement that breaks the journal before the application goes down.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("DELETE FROM journals.aggregates WHERE aggregate_type = 'sales.invoice'", "journal_table_no_row")]
    [InlineData(
        "UPDATE journals.aggregates SET table_name = 'sales_bill' WHERE aggregate_type = 'sales.invoice'",
        "journal_table_other_row")]
    [InlineData("DROP TABLE journals.sales_invoice", "journal_table_no_table")]
    public async Task GivenBrokenCatalogWhenDeletingAJournalTableThenFailsAndChangesNothing(
        string breakTheJournal,
        string databaseName)
    {
        const string journal =
            """
            SELECT (SELECT string_agg(aggregate_type || '=' || table_name, ',' ORDER BY aggregate_type)
                    FROM journals.aggregates)
                || ';' || (SELECT string_agg(table_schema || '.' || table_name, ',' ORDER BY table_schema, table_name)
                    FROM information_schema.tables WHERE table_schema IN ('journals', 'snapshots'))
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheJournal, cancellationToken);
        var before = await database.ScalarAsync<string>(journal, cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationDown(Applications, 0));

        Assert.Contains("sales", FindCatalogError(exception).Message, StringComparison.Ordinal);
        Assert.Equal(before, await database.ScalarAsync<string>(journal, cancellationToken));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM public.\"VersionInfo\" WHERE \"Version\" = $1",
            cancellationToken,
            SecondApplicationVersion));
    }

    /// <summary>
    /// <c>Create.JournalTable</c> creates the aggregate type's snapshot table too, in the shape Cairn's migration
    /// gives the snapshot tables of aggregate types created before it.
    /// </summary>
    /// <param name="tableName">The snapshot table.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("sales_order", "journal_table_snapshot_order")]
    [InlineData("sales_invoice", "journal_table_snapshot_invoice")]
    public async Task GivenJournalWhenCreatingAJournalTableThenCreatesItsSnapshotTable(
        string tableName,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(databaseName, cancellationToken);

        var columns = await SnapshotTableShape.ReadColumnsAsync(database, tableName, cancellationToken);
        var constraints = await SnapshotTableShape.ReadConstraintsAsync(database, tableName, cancellationToken);

        Assert.Equal(SnapshotTableShape.ExpectedColumns, columns);
        Assert.Equal(SnapshotTableShape.ExpectedConstraints(tableName), constraints);
    }

    /// <summary>
    /// The role named in the migration may read, insert, and update its snapshots, and never delete them.
    /// </summary>
    /// <param name="privilege">The privilege.</param>
    /// <param name="expected">Whether the role has it.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("SELECT", true, "snapshot_table_grant_select")]
    [InlineData("INSERT", true, "snapshot_table_grant_insert")]
    [InlineData("UPDATE", true, "snapshot_table_grant_update")]
    [InlineData("DELETE", false, "snapshot_table_grant_delete")]
    [InlineData("TRUNCATE", false, "snapshot_table_grant_truncate")]
    [InlineData("REFERENCES", false, "snapshot_table_grant_references")]
    [InlineData("TRIGGER", false, "snapshot_table_grant_trigger")]
    public async Task GivenRoleWhenCreatingAJournalTableThenGrantsOnlySelectInsertAndUpdateOnTheSnapshotTable(
        string privilege,
        bool expected,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(databaseName, cancellationToken);

        var actual = await database.ScalarAsync<bool>(
            "SELECT has_table_privilege($1, 'snapshots.sales_order', $2)",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role,
            privilege);

        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// The role may use the <c>snapshots</c> schema, and not create in it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenCreatingAJournalTableThenGrantsUsageOnTheSnapshotsSchema()
    {
        const string schema =
            """
            SELECT has_schema_privilege($1, 'snapshots', 'USAGE')
               AND NOT has_schema_privilege($1, 'snapshots', 'CREATE')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_grant_schema", cancellationToken);

        var actual = await database.ScalarAsync<bool>(schema, cancellationToken, M20261221130000CreateSalesOrderJournal.Role);

        Assert.True(actual);
    }

    /// <summary>
    /// Acting as the role, a snapshot can be written, replaced, and read, and not deleted.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleWhenWritingAndDeletingASnapshotThenOnlyTheDeleteIsDenied()
    {
        const string insert =
            """
            INSERT INTO snapshots.sales_order
                (organization, aggregate_id, version, event_id, state_version, state_hash, data)
            VALUES ('org-01', 'order-01', 1, $1, 1, 'hash', '{"total": 10}')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_as_role", cancellationToken);
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using (var setRole = new NpgsqlCommand($"SET ROLE {M20261221130000CreateSalesOrderJournal.Role}", connection))
        {
            await setRole.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var write = new NpgsqlCommand(insert, connection))
        {
            write.Parameters.Add(new NpgsqlParameter { Value = Uuid(1) });
            await write.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var replace = new NpgsqlCommand("UPDATE snapshots.sales_order SET version = 2", connection))
        {
            await replace.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var read = new NpgsqlCommand("SELECT version FROM snapshots.sales_order", connection);
        var version = await read.ExecuteScalarAsync(cancellationToken);
        await using var delete = new NpgsqlCommand("DELETE FROM snapshots.sales_order", connection);
        var exception = await Assert.ThrowsAsync<PostgresException>(() => delete.ExecuteNonQueryAsync(cancellationToken));

        Assert.Equal(2, version);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, exception.SqlState);
    }

    /// <summary>
    /// With no role, nothing is granted on the snapshot table either.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoRoleWhenCreatingAJournalTableThenGrantsNothingOnTheSnapshotTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_no_role", cancellationToken);

        var acl = await database.ScalarAsync<string>(
            "SELECT relacl::text FROM pg_class WHERE oid = 'snapshots.sales_invoice'::regclass",
            cancellationToken);

        Assert.Null(acl);
    }

    /// <summary>
    /// Migrating the application down deletes the snapshot tables with the journal tables, and keeps the role's
    /// <c>USAGE</c> on the <c>snapshots</c> schema, which other snapshot tables still need.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotTablesWhenMigratingTheApplicationDownThenDeletesThemAndKeepsTheSchemaGrant()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_down", cancellationToken);

        database.MigrateApplicationDown(Applications, 0);

        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.tables WHERE table_schema = 'snapshots'",
            cancellationToken));
        Assert.True(await database.ScalarAsync<bool>(
            "SELECT has_schema_privilege($1, 'snapshots', 'USAGE')",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role));
    }

    /// <summary>
    /// A snapshot is a cache, so a snapshot table that's already gone doesn't stop the journal table being deleted.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoSnapshotTableWhenDeletingAJournalTableThenDeletesTheJournalTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_already_gone", cancellationToken);
        await database.ScalarAsync<object>("DROP TABLE snapshots.sales_invoice", cancellationToken);

        database.MigrateApplicationDown(Applications, FirstApplicationVersion);

        Assert.Null(await database.ScalarAsync<string>(
            "SELECT to_regclass('journals.sales_invoice')::text",
            cancellationToken));
        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM journals.aggregates WHERE aggregate_type = 'sales.invoice'",
            cancellationToken));
        Assert.NotNull(await database.ScalarAsync<string>(
            "SELECT to_regclass('journals.sales_order')::text",
            cancellationToken));
    }

    /// <summary>
    /// On a Cairn schema from before the <c>snapshots</c> schema, deleting a journal table deletes it and its catalog
    /// row, and Cairn's migration and the application can then go up again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCairnSchemaWithoutSnapshotsWhenDeletingTheJournalTablesThenDeletesThem()
    {
        const string journalTables =
            "SELECT count(*) FROM pg_catalog.pg_tables WHERE schemaname = 'journals' AND tablename <> 'aggregates'";
        const string snapshotTables = "SELECT count(*) FROM pg_catalog.pg_tables WHERE schemaname = 'snapshots'";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_schema_not_yet", cancellationToken);
        database.MigrateCairnDown(PreviousCairnVersion);

        database.MigrateApplicationDown(Applications, 0);

        Assert.Equal(0L, await database.ScalarAsync<long>(journalTables, cancellationToken));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.aggregates", cancellationToken));
        database.MigrateCairnUp();
        database.MigrateApplicationUp(Applications);
        Assert.Equal(2L, await database.ScalarAsync<long>(snapshotTables, cancellationToken));
    }

    /// <summary>
    /// Migrating the application up again after down creates the snapshot tables again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDeletedSnapshotTablesWhenMigratingTheApplicationUpAgainThenCreatesThemAgain()
    {
        const string tables =
            """
            SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables
            WHERE table_schema = 'snapshots'
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync("snapshot_table_up_again", cancellationToken);
        database.MigrateApplicationDown(Applications, 0);

        database.MigrateApplicationUp(Applications);

        Assert.Equal("sales_invoice,sales_order", await database.ScalarAsync<string>(tables, cancellationToken));
    }

    private static InvalidOperationException FindCatalogError(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is InvalidOperationException found)
            {
                return found;
            }
        }

        throw new Xunit.Sdk.XunitException($"No InvalidOperationException in: {exception}");
    }

    private static Guid Uuid(int value) => new($"00000000-0000-7000-8000-{value:D12}");

    private static async Task InsertAsync(
        JournalDatabase database,
        string table,
        int version,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await InsertAsync(connection, table, version, id, cancellationToken);
    }

    private static async Task InsertAsync(
        NpgsqlConnection connection,
        string table,
        int version,
        Guid id,
        CancellationToken cancellationToken)
    {
        var sql = table switch
        {
            "sales_order" => InsertSalesOrder,
            "sales_invoice" => InsertSalesInvoice,
            _ => throw new ArgumentOutOfRangeException(nameof(table), table, "Not a test journal table."),
        };
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = version });
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<JournalDatabase> MigrateAsync(string name, CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateApplicationUp(Applications);
        return database;
    }
}
