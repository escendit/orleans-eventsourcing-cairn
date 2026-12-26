// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Xunit;

/// <summary>
/// Runs Cairn's migration that creates the view <c>journals.schema_version</c>, which lets the silo's role read Cairn's
/// schema version, up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261222080453ExposeSchemaVersionTests(PostgreSqlContainerFixture postgres)
{
    // The view reports the version of Cairn's latest migration, which is later than this one.
    private const long LatestVersion = 20261224100000;

    private const long PreviousVersion = 20261221120000;

    private const string ReadVersion = "SELECT version FROM journals.schema_version";

    private const string ViewExists =
        "SELECT 1 FROM information_schema.views WHERE table_schema = 'journals' AND table_name = 'schema_version'";

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// Migrating an empty database up creates the view, which reports the latest version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpThenTheViewReportsTheLatestVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_up", cancellationToken);

        database.MigrateCairnUp();

        Assert.Equal(LatestVersion, await database.ScalarAsync<long>(ReadVersion, cancellationToken));
    }

    /// <summary>
    /// Migrating a database at the previous version up creates the view.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPreviousVersionWhenMigratingUpThenTheViewReportsTheLatestVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_from_previous", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousVersion);

        database.MigrateCairnUp();

        Assert.Equal(LatestVersion, await database.ScalarAsync<long>(ReadVersion, cancellationToken));
    }

    /// <summary>
    /// Migrating down to the previous version drops the view, and keeps the journal.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenMigratingDownThenDropsTheView()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_down", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateCairnDown(PreviousVersion);

        Assert.False(await database.ExistsAsync(ViewExists, cancellationToken));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.tables WHERE table_schema = 'journals' AND table_name = 'aggregates'",
            cancellationToken));
    }

    /// <summary>
    /// Migrating up again after down creates the view again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenCreatesTheViewAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_up_again", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(0);

        database.MigrateCairnUp();

        Assert.Equal(LatestVersion, await database.ScalarAsync<long>(ReadVersion, cancellationToken));
    }

    /// <summary>
    /// A role granted a journal table before the migration can read the view after it, without a right on the
    /// version table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRoleGrantedBeforeTheMigrationWhenMigratingUpThenTheRoleCanReadTheView()
    {
        const string privileges =
            """
            SELECT has_table_privilege($1, 'journals.schema_version', 'SELECT')
               AND NOT has_table_privilege($1, 'journals.schema_version', 'INSERT')
               AND NOT has_table_privilege($1, 'public.cairn_version_info', 'SELECT')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_old_grants", cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousVersion);
        database.MigrateApplicationUp(Applications);

        database.MigrateCairnUp();

        Assert.True(await database.ScalarAsync<bool>(
            privileges,
            cancellationToken,
            M20261221130000CreateSalesOrderJournal.Role));
    }

    /// <summary>
    /// With a version table of its own schema and name, the view reads that table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCustomVersionTableWhenMigratingUpThenTheViewReadsIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "schema_version_custom", cancellationToken);
        await database.ScalarAsync<object>("CREATE SCHEMA cairn_meta", cancellationToken);

        database.MigrateCairnUp(options =>
        {
            options.VersionTableSchemaName = "cairn_meta";
            options.VersionTableName = "journal_versions";
        });

        Assert.Equal(LatestVersion, await database.ScalarAsync<long>(ReadVersion, cancellationToken));
        Assert.True(await database.ExistsAsync(
            """
            SELECT 1 FROM pg_catalog.pg_depend AS dependency
            JOIN pg_catalog.pg_rewrite AS rule ON rule.oid = dependency.objid
            WHERE rule.ev_class = 'journals.schema_version'::regclass
              AND dependency.refobjid = 'cairn_meta.journal_versions'::regclass
            """,
            cancellationToken));
    }
}
