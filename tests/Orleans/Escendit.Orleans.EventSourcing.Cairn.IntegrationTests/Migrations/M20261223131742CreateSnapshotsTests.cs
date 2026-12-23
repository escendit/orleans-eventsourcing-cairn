// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Xunit;

/// <summary>
/// Runs Cairn's migration that creates the <c>snapshots</c> schema, and a snapshot table for every aggregate type
/// already in the catalog, up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261223131742CreateSnapshotsTests(PostgreSqlContainerFixture postgres)
{
    private const long Version = 20261223131742;

    private const long PreviousVersion = 20261222080453;

    // A role that may only read a journal table, such as a reporting role: it gets nothing on the snapshot table.
    private const string ReaderRole = "journal_reader";

    private const string SchemaExists = "SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = 'snapshots'";

    private const string SnapshotTables =
        """
        SELECT coalesce(string_agg(relname, ',' ORDER BY relname), '')
        FROM pg_catalog.pg_class
        WHERE relnamespace = to_regnamespace('snapshots') AND relkind = 'r'
        """;

    private const string JournalTables =
        """
        SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.tables
        WHERE table_schema = 'journals' AND table_type = 'BASE TABLE'
        """;

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// Migrating an empty database up creates the <c>snapshots</c> schema, with no tables, since the catalog is
    /// empty.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpThenCreatesAnEmptySnapshotsSchema()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "snapshots_up", cancellationToken);

        database.MigrateCairnUp();

        Assert.True(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.Equal(string.Empty, await database.ScalarAsync<string>(SnapshotTables, cancellationToken));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM public.cairn_version_info WHERE version = $1",
            cancellationToken,
            Version));
    }

    /// <summary>
    /// Journal tables created before the migration get no snapshot table, and the migration then creates one for
    /// each aggregate type in the catalog.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTablesWhenMigratingUpThenCreatesASnapshotTableForEach()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_existing", cancellationToken);
        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));

        database.MigrateCairnUp();

        Assert.Equal("sales_invoice,sales_order", await database.ScalarAsync<string>(SnapshotTables, cancellationToken));
    }

    /// <summary>
    /// Each snapshot table the migration creates has the columns and constraints of ADR 0004, and no foreign key.
    /// </summary>
    /// <param name="tableName">The snapshot table.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("sales_order", "snapshots_shape_order")]
    [InlineData("sales_invoice", "snapshots_shape_invoice")]
    public async Task GivenJournalTablesWhenMigratingUpThenEachSnapshotTableHasTheShape(
        string tableName,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync(databaseName, cancellationToken);

        database.MigrateCairnUp();

        Assert.Equal(
            SnapshotTableShape.ExpectedColumns,
            await SnapshotTableShape.ReadColumnsAsync(database, tableName, cancellationToken));
        Assert.Equal(
            SnapshotTableShape.ExpectedConstraints(tableName),
            await SnapshotTableShape.ReadConstraintsAsync(database, tableName, cancellationToken));
    }

    /// <summary>
    /// A role that may append to a journal table gets <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on its
    /// snapshot table, and nothing more.
    /// </summary>
    /// <param name="privilege">The privilege.</param>
    /// <param name="expected">Whether the role has it.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("SELECT", true, "snapshots_grant_select")]
    [InlineData("INSERT", true, "snapshots_grant_insert")]
    [InlineData("UPDATE", true, "snapshots_grant_update")]
    [InlineData("DELETE", false, "snapshots_grant_delete")]
    [InlineData("TRUNCATE", false, "snapshots_grant_truncate")]
    [InlineData("REFERENCES", false, "snapshots_grant_references")]
    [InlineData("TRIGGER", false, "snapshots_grant_trigger")]
    public async Task GivenRoleGrantedBeforeTheMigrationWhenMigratingUpThenGrantsTheSnapshotTable(
        string privilege,
        bool expected,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync(databaseName, cancellationToken);

        database.MigrateCairnUp();

        var actual = await database.ScalarAsync<bool>(
            "SELECT has_table_privilege($1, 'snapshots.sales_order', $2)",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role,
            privilege);
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// A role that may append to a journal table may use the <c>snapshots</c> schema, but not create in it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleGrantedBeforeTheMigrationWhenMigratingUpThenGrantsUsageOnTheSchema()
    {
        const string schema =
            """
            SELECT has_schema_privilege($1, 'snapshots', 'USAGE')
               AND NOT has_schema_privilege($1, 'snapshots', 'CREATE')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_grant_schema", cancellationToken);

        database.MigrateCairnUp();

        Assert.True(await database.ScalarAsync<bool>(
            schema,
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role));
    }

    /// <summary>
    /// A role that may only read a journal table, and a journal table granted to no role, get nothing on the
    /// snapshot tables.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenReaderRoleAndUngrantedTableWhenMigratingUpThenGrantsThemNothing()
    {
        const string reader =
            """
            SELECT has_table_privilege($1, 'snapshots.sales_order', 'SELECT')
                OR has_schema_privilege($1, 'snapshots', 'USAGE')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_grant_reader", cancellationToken);
        await database.EnsureRoleAsync(ReaderRole, cancellationToken);
        await database.ScalarAsync<object>($"GRANT SELECT ON TABLE journals.sales_order TO {ReaderRole}", cancellationToken);

        database.MigrateCairnUp();

        Assert.False(await database.ScalarAsync<bool>(reader, cancellationToken, ReaderRole));
        Assert.Null(await database.ScalarAsync<string>(
            "SELECT relacl::text FROM pg_class WHERE oid = 'snapshots.sales_invoice'::regclass",
            cancellationToken));
    }

    /// <summary>
    /// A <c>snapshots</c> schema that's already there isn't shared: the migration fails naming it, and changes
    /// nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsSchemaExistsWhenMigratingUpThenFailsAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_taken", cancellationToken);
        await database.ScalarAsync<object>("CREATE SCHEMA snapshots", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateCairnUp());

        Assert.Contains("snapshots", FindError(exception).Message, StringComparison.Ordinal);
        Assert.Equal(string.Empty, await database.ScalarAsync<string>(SnapshotTables, cancellationToken));
        Assert.Equal(
            PreviousVersion,
            await database.ScalarAsync<long>("SELECT max(version) FROM public.cairn_version_info", cancellationToken));
    }

    /// <summary>
    /// Migrating down to the previous version drops the snapshot tables and the schema, and keeps the journal.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotTablesWhenMigratingDownThenDropsThemAndKeepsTheJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_down", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateCairnDown(PreviousVersion);

        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.Equal(
            "aggregates,sales_invoice,sales_order",
            await database.ScalarAsync<string>(JournalTables, cancellationToken));
        Assert.Equal(2L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.aggregates", cancellationToken));
    }

    /// <summary>
    /// Migrating up again after down creates the snapshot tables again, with their grants.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenCreatesTheSnapshotTablesAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("snapshots_up_again", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousVersion);

        database.MigrateCairnUp();

        Assert.Equal("sales_invoice,sales_order", await database.ScalarAsync<string>(SnapshotTables, cancellationToken));
        Assert.True(await database.ScalarAsync<bool>(
            "SELECT has_table_privilege($1, 'snapshots.sales_order', 'UPDATE')",
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role));
    }

    /// <summary>
    /// From an empty database, Cairn's migrations go up, all the way down, and up again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpDownAndUpThenCreatesTheSchemaAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "snapshots_round_trip", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(0);
        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));

        database.MigrateCairnUp();

        Assert.True(await database.ExistsAsync(SchemaExists, cancellationToken));
    }

    private static InvalidOperationException FindError(Exception exception)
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

    // Cairn at the version before this migration, with the application's journal tables: sales.order granted to the
    // silo's role, and sales.invoice granted to none.
    private async Task<JournalDatabase> MigrateToPreviousWithJournalTablesAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousVersion);
        database.MigrateApplicationUp(Applications);
        return database;
    }
}
