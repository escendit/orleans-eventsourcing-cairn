// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

/// <summary>
/// Runs Cairn's migration that builds the relay's index, <c>&lt;table&gt;_relay_idx (transaction_id, position)</c>,
/// on every journal table, concurrently and outside a transaction (ADR 0007), up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261224100100CreateRelayIndexesTests(PostgreSqlContainerFixture postgres)
{
    private const long Version = 20261224100100;

    private const long PreviousVersion = 20261224100000;

    private const string LatestVersion = "SELECT max(version) FROM public.cairn_version_info";

    // The index's definition and whether it's valid, or null when there's none.
    private const string RelayIndex =
        """
        SELECT pg_get_indexdef(index.indexrelid) || ' ' || index.indisvalid::text
        FROM pg_catalog.pg_index AS index
        WHERE index.indexrelid = to_regclass('journals.' || $1 || '_relay_idx')
        """;

    private const string RelayIndexOid = "SELECT to_regclass('journals.' || $1 || '_relay_idx')::oid";

    private const string InsertSalesOrder =
        """
        INSERT INTO journals.sales_order
            (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                authtype, authid, occurred_at, raised_at)
        VALUES (
            'org-01', $1, 1, $2, '/sales/order', 'com.example.sales.order.placed.v1', 'application/json',
            '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z', '2027-01-15T09:30:00Z')
        """;

    private static readonly string Applications = typeof(M20261221130000CreateSalesOrderJournal).Namespace!;

    /// <summary>
    /// Every catalogued journal table gets a valid index on <c>(transaction_id, position)</c>.
    /// </summary>
    /// <param name="tableName">The journal table.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("sales_order", "relay_index_order")]
    [InlineData("sales_invoice", "relay_index_invoice")]
    public async Task GivenJournalTablesWhenMigratingUpThenBuildsTheRelayIndexOnEach(
        string tableName,
        string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync(databaseName, cancellationToken);

        database.MigrateCairnUp();

        Assert.Equal(
            $"CREATE INDEX {tableName}_relay_idx ON journals.{tableName} USING btree (transaction_id, \"position\") true",
            await database.ScalarAsync<string>(RelayIndex, cancellationToken, tableName));
        Assert.Equal(Version, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// A concurrent build that failed leaves an invalid index behind. Running the migration again drops it and builds
    /// the index again, instead of skipping it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenInvalidIndexLeftByAFailedBuildWhenMigratingUpThenBuildsItAgain()
    {
        const string failingBuild =
            "CREATE UNIQUE INDEX CONCURRENTLY sales_order_relay_idx ON journals.sales_order (organization)";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_invalid", cancellationToken);
        await database.ScalarAsync<object>(InsertSalesOrder, cancellationToken, "order-01", new Guid(1, 0, 0, new byte[8]));
        await database.ScalarAsync<object>(InsertSalesOrder, cancellationToken, "order-02", new Guid(2, 0, 0, new byte[8]));
        var failure = await Assert.ThrowsAsync<PostgresException>(() => database.ScalarAsync<object>(failingBuild, cancellationToken));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.EndsWith(" false", await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_order"), StringComparison.Ordinal);

        database.MigrateCairnUp();

        Assert.Equal(
            "CREATE INDEX sales_order_relay_idx ON journals.sales_order USING btree (transaction_id, \"position\") true",
            await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_order"));
    }

    /// <summary>
    /// A run that stopped after some tables leaves their valid indexes in place: the next run keeps them, and builds
    /// the rest.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSomeIndexesBuiltWhenMigratingUpThenKeepsThemAndBuildsTheRest()
    {
        const string built =
            "CREATE INDEX sales_order_relay_idx ON journals.sales_order (transaction_id, position)";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_partly", cancellationToken);
        await database.ScalarAsync<object>(built, cancellationToken);
        var oid = await database.ScalarAsync<uint>(RelayIndexOid, cancellationToken, "sales_order");

        database.MigrateCairnUp();

        Assert.Equal(oid, await database.ScalarAsync<uint>(RelayIndexOid, cancellationToken, "sales_order"));
        Assert.EndsWith(" true", await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_invoice"), StringComparison.Ordinal);
    }

    /// <summary>
    /// Cairn's runner can't hold one transaction for the whole session, which this migration can't run in: it stops
    /// before migrating anything, and says why.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTransactionPerSessionWhenMigratingUpThenFailsBeforeMigratingAnything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_session", cancellationToken);

        var exception = Assert.ThrowsAny<OptionsValidationException>(() => database.MigrateCairnUp(services =>
            services.Configure<RunnerOptions>(options => options.TransactionPerSession = true)));

        Assert.Contains(nameof(RunnerOptions.TransactionPerSession), exception.Message, StringComparison.Ordinal);
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// A runner that holds a transaction for the session anyway, without Cairn's check of its options, still gets
    /// Cairn's message instead of PostgreSQL's, and nothing is migrated. FluentMigrator runs a migration that asks for
    /// no transaction inside the session's; if a later FluentMigrator stops doing so, this test fails.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSessionTransactionWithoutTheOptionsCheckWhenMigratingUpThenTheMigrationRefusesToRun()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_backstop", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateCairnUp(services =>
        {
            services.RemoveAll<IValidateOptions<RunnerOptions>>();
            services.Configure<RunnerOptions>(options => options.TransactionPerSession = true);
        }));

        Assert.Contains("outside a transaction", FindError<InvalidOperationException>(exception).Message, StringComparison.Ordinal);
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_order"));
    }

    /// <summary>
    /// Migrating down drops the relay's index from every journal table, and keeps the column.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelayIndexesWhenMigratingDownThenDropsThemAndKeepsTheColumn()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_down", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateCairnDown(PreviousVersion);

        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_order"));
        Assert.Null(await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_invoice"));
        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.columns WHERE table_name = 'sales_order' AND column_name = 'transaction_id'",
            cancellationToken));
    }

    /// <summary>
    /// Migrating up again after down builds the indexes again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenBuildsTheIndexesAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_index_up_again", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousVersion);

        database.MigrateCairnUp();

        Assert.EndsWith(" true", await database.ScalarAsync<string>(RelayIndex, cancellationToken, "sales_order"), StringComparison.Ordinal);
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

    // Cairn at the version before this migration, with the application's journal tables in the shape it leaves them:
    // the column, and no index yet.
    private async Task<JournalDatabase> MigrateToPreviousWithJournalTablesAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp(20261223131742);
        database.MigrateApplicationUp(Applications);
        await JournalVersionOne.StripRelayColumnAsync(database, cancellationToken);
        database.MigrateCairnUp(PreviousVersion);
        return database;
    }
}
