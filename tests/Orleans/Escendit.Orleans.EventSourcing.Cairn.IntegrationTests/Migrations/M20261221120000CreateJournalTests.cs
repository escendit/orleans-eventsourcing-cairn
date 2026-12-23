// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Xunit;

/// <summary>
/// Runs Cairn's first migration, which creates the <c>journals</c> schema, the catalog <c>journals.aggregates</c>, and
/// the shared <c>journals.position</c> sequence, up, down, and up again.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class M20261221120000CreateJournalTests(PostgreSqlContainerFixture postgres)
{
    private const long Version = 20261221120000;

    /// <summary>
    /// Migrating an empty database up creates the schema, the catalog, and the sequence.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpThenCreatesTheJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "create_journal_up", cancellationToken);

        database.MigrateCairnUp();

        await AssertJournalExistsAsync(database, cancellationToken);
    }

    /// <summary>
    /// Migrating up records the version in Cairn's own table, and leaves FluentMigrator's default table alone.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEmptyDatabaseWhenMigratingUpThenRecordsTheVersionInCairnsOwnTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "create_journal_version", cancellationToken);

        database.MigrateCairnUp();

        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM public.cairn_version_info WHERE version = $1",
            cancellationToken,
            Version));
        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.tables WHERE table_name = 'VersionInfo'",
            cancellationToken));
    }

    /// <summary>
    /// Migrating down removes the schema, the catalog, and the sequence, and the version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenMigratingDownThenRemovesTheJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "create_journal_down", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateCairnDown(0);

        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.schemata WHERE schema_name = 'journals'",
            cancellationToken));
        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM public.cairn_version_info WHERE version = $1",
            cancellationToken,
            Version));
    }

    /// <summary>
    /// Migrating up again after down creates the journal again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDownDatabaseWhenMigratingUpAgainThenCreatesTheJournalAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "create_journal_up_again", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(0);

        database.MigrateCairnUp();

        await AssertJournalExistsAsync(database, cancellationToken);
    }

    /// <summary>
    /// The catalog holds one row per aggregate type, and a table name belongs to one aggregate type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCatalogWhenTwoAggregateTypesShareATableNameThenRejectsTheSecond()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "create_journal_catalog", cancellationToken);
        database.MigrateCairnUp();
        await database.ScalarAsync<object>(
            "INSERT INTO journals.aggregates (aggregate_type, table_name) VALUES ('sales.order', 'sales_order')",
            cancellationToken);

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => database.ScalarAsync<object>(
            "INSERT INTO journals.aggregates (aggregate_type, table_name) VALUES ('sales_order', 'sales_order')",
            cancellationToken));

        Assert.Equal(Npgsql.PostgresErrorCodes.UniqueViolation, exception.SqlState);
    }

    private static async Task AssertJournalExistsAsync(JournalDatabase database, CancellationToken cancellationToken)
    {
        const string catalogColumns =
            """
            SELECT string_agg(column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY ordinal_position)
            FROM information_schema.columns
            WHERE table_schema = 'journals' AND table_name = 'aggregates'
            """;
        const string createdAtDefault =
            """
            SELECT column_default FROM information_schema.columns
            WHERE table_schema = 'journals' AND table_name = 'aggregates' AND column_name = 'created_at'
            """;
        const string catalogConstraints =
            """
            SELECT string_agg(conname || ' ' || pg_get_constraintdef(oid), ' | ' ORDER BY contype, conname)
            FROM pg_constraint
            WHERE conrelid = 'journals.aggregates'::regclass AND contype <> 'n'
            """;
        const string sequenceType =
            """
            SELECT data_type FROM information_schema.sequences
            WHERE sequence_schema = 'journals' AND sequence_name = 'position'
            """;

        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.schemata WHERE schema_name = 'journals'",
            cancellationToken));
        Assert.Equal(
            "aggregate_type:text:NO,table_name:text:NO,created_at:timestamp with time zone:NO",
            await database.ScalarAsync<string>(catalogColumns, cancellationToken));
        Assert.Equal(
            "aggregates_pkey PRIMARY KEY (aggregate_type) | aggregates_table_name_key UNIQUE (table_name)",
            await database.ScalarAsync<string>(catalogConstraints, cancellationToken));
        Assert.Equal("CURRENT_TIMESTAMP", await database.ScalarAsync<string>(createdAtDefault, cancellationToken));
        Assert.Equal("bigint", await database.ScalarAsync<string>(sequenceType, cancellationToken));
    }
}
