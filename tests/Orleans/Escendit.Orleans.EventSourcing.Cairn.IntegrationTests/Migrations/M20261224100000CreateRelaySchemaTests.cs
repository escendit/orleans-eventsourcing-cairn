// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Runs Cairn's migration that creates the <c>relays</c> schema with its checkpoints (ADR 0007), and leaves every
/// journal table as it is (ADR 0009), up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261224100000CreateRelaySchemaTests(PostgreSqlContainerFixture postgres)
{
    private const long Version = 20261224100000;

    private const long PreviousVersion = 20261223131742;

    private const string SchemaExists = "SELECT 1 FROM pg_catalog.pg_namespace WHERE nspname = 'relays'";

    private const string LatestVersion = "SELECT max(version) FROM public.cairn_version_info";

    // Every column of a journal table, with its type, nullability, and default, and every index on it.
    private const string Shape =
        """
        SELECT (SELECT string_agg(
                    column_name || ':' || data_type || ':' || is_nullable || ':' || coalesce(column_default, ''),
                    ',' ORDER BY ordinal_position)
                FROM information_schema.columns
                WHERE table_schema = 'journals' AND table_name = $1)
            || ' | ' ||
               (SELECT string_agg(indexname, ',' ORDER BY indexname) FROM pg_catalog.pg_indexes
                WHERE schemaname = 'journals' AND tablename = $1)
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
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_schema_up", cancellationToken);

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
    /// The journal tables catalogued before the migration keep their shape and their files: no relay column, no relay
    /// index, and no rewrite. An application opts each in with <c>Create.RelaySource</c>.
    /// </summary>
    /// <param name="tableName">The journal table.</param>
    /// <param name="databaseName">The test's database.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("sales_order", "relay_schema_order")]
    [InlineData("sales_invoice", "relay_schema_invoice")]
    public async Task GivenJournalTablesWhenMigratingUpThenLeavesThemAsTheyAre(string tableName, string databaseName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync(databaseName, cancellationToken);
        var shape = await database.ScalarAsync<string>(Shape, cancellationToken, tableName);
        var fileNode = await database.ScalarAsync<uint>(FileNode, cancellationToken, $"journals.{tableName}");

        database.MigrateCairnUp(Version);

        Assert.Equal(shape, await database.ScalarAsync<string>(Shape, cancellationToken, tableName));
        Assert.DoesNotContain("transaction_id", shape, StringComparison.Ordinal);
        Assert.DoesNotContain("_relay_idx", shape, StringComparison.Ordinal);
        Assert.Equal(fileNode, await database.ScalarAsync<uint>(FileNode, cancellationToken, $"journals.{tableName}"));
    }

    /// <summary>
    /// A <c>relays</c> schema that's already there isn't shared: the migration fails naming it, and changes nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRelaysSchemaExistsWhenMigratingUpThenFailsAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_schema_taken", cancellationToken);
        await database.ScalarAsync<object>("CREATE SCHEMA relays", cancellationToken);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateCairnUp(Version));

        Assert.Contains("relays", FindError<InvalidOperationException>(exception).Message, StringComparison.Ordinal);
        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM pg_catalog.pg_class WHERE relname = 'checkpoints'",
            cancellationToken));
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// Cairn's runner can't hold one transaction for the whole session: it stops before migrating anything, and says
    /// why.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTransactionPerSessionWhenMigratingUpThenFailsBeforeMigratingAnything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_schema_session", cancellationToken);

        var exception = Assert.ThrowsAny<OptionsValidationException>(() => database.MigrateCairnUp(services =>
            services.Configure<RunnerOptions>(options => options.TransactionPerSession = true)));

        Assert.Contains(nameof(RunnerOptions.TransactionPerSession), exception.Message, StringComparison.Ordinal);
        Assert.Equal(PreviousVersion, await database.ScalarAsync<long>(LatestVersion, cancellationToken));
    }

    /// <summary>
    /// Migrating down drops the checkpoints and the schema, and keeps the events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenMigratingDownThenDropsTheSchemaAndKeepsTheEvents()
    {
        const string insert =
            """
            INSERT INTO journals.sales_order
                (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                    authtype, authid, occurred_at, raised_at)
            VALUES (
                'org-01', 'order-01', 1, gen_random_uuid(), '/sales/order', 'com.example.sales.order.placed.v1',
                'application/json', '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z',
                '2027-01-15T09:30:00Z')
            """;
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_schema_down", cancellationToken);
        database.MigrateCairnUp(Version);
        await database.ScalarAsync<object>(insert, cancellationToken);

        database.MigrateCairnDown(PreviousVersion);

        Assert.False(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.Equal(1L, await database.ScalarAsync<long>("SELECT count(*) FROM journals.sales_order", cancellationToken));
    }

    /// <summary>
    /// Migrating up again after down creates the schema again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenCreatesTheSchemaAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateToPreviousWithJournalTablesAsync("relay_schema_up_again", cancellationToken);
        database.MigrateCairnUp(Version);
        database.MigrateCairnDown(PreviousVersion);

        database.MigrateCairnUp(Version);

        Assert.True(await database.ExistsAsync(SchemaExists, cancellationToken));
        Assert.True(await database.ExistsAsync("SELECT 1 WHERE to_regclass('relays.checkpoints') IS NOT NULL", cancellationToken));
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

    // Cairn at the version before this migration, with the application's journal tables.
    private async Task<JournalDatabase> MigrateToPreviousWithJournalTablesAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
        database.MigrateCairnUp(PreviousVersion);
        database.MigrateApplicationUp(Applications);
        return database;
    }
}
