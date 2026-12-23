// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.QuotedRole;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Npgsql;
using Xunit;

/// <summary>
/// Grants the snapshot table to a role whose name needs quoting, on PostgreSQL: through <c>Create.JournalTable</c>,
/// and through Cairn's migration that creates the snapshot tables of journal tables created before it.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class QuotedRoleSnapshotTableTests(PostgreSqlContainerFixture postgres)
{
    private const long PreviousCairnVersion = 20261222080453;

    // The role's rights on snapshots.sales_quote, and its USAGE on the schema.
    private const string Privileges =
        """
        SELECT string_agg(p || '=' || has_table_privilege($1, 'snapshots.sales_quote', p), ',' ORDER BY p)
            || ';USAGE=' || has_schema_privilege($1, 'snapshots', 'USAGE')
        FROM unnest(ARRAY['DELETE', 'INSERT', 'SELECT', 'TRUNCATE', 'UPDATE']) AS p
        """;

    private const string Expected = "DELETE=false,INSERT=true,SELECT=true,TRUNCATE=false,UPDATE=true;USAGE=true";

    // Roles belong to the server, so tests share them. The name is a literal here, escaped by hand.
    private const string EnsureRole =
        """
        DO $$
        BEGIN
            CREATE ROLE "Quoted'Silo""Writer" NOLOGIN;
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END
        $$
        """;

    private static readonly string Application = typeof(M20261221130000CreateQuotedJournal).Namespace!;

    /// <summary>
    /// <c>Create.JournalTable</c> grants the snapshot table to the role, quoted, with no more rights than the silo
    /// needs.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenQuotedRoleWhenCreatingAJournalTableThenGrantsTheSnapshotTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("quoted_role_create", cancellationToken);
        database.MigrateCairnUp();

        database.MigrateApplicationUp(Application);

        Assert.Equal(
            Expected,
            await database.ScalarAsync<string>(Privileges, cancellationToken, M20261221130000CreateQuotedJournal.Role));
    }

    /// <summary>
    /// Cairn's migration grants the snapshot table to the role that may append to the journal table, quoted, also
    /// after a round trip down and up.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenQuotedRoleGrantedBeforeTheMigrationWhenMigratingUpThenGrantsTheSnapshotTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("quoted_role_migration", cancellationToken);
        database.MigrateCairnUp();
        database.MigrateCairnDown(PreviousCairnVersion);
        database.MigrateApplicationUp(Application);

        database.MigrateCairnUp();
        var first = await database.ScalarAsync<string>(
            Privileges,
            cancellationToken,
            M20261221130000CreateQuotedJournal.Role);
        database.MigrateCairnDown(PreviousCairnVersion);
        database.MigrateCairnUp();
        var again = await database.ScalarAsync<string>(
            Privileges,
            cancellationToken,
            M20261221130000CreateQuotedJournal.Role);

        Assert.Equal(Expected, first);
        Assert.Equal(Expected, again);
    }

    private async Task<JournalDatabase> CreateAsync(string name, CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await using var command = database.DataSource.CreateCommand(EnsureRole);
        await command.ExecuteNonQueryAsync(cancellationToken);
        return database;
    }
}
