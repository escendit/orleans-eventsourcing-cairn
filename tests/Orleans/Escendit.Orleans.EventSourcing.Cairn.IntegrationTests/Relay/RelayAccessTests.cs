// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Xunit;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;
using RelayPerType = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayPerType.M20261221130100GrantRelayAccess;
using RelayQuoted = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayQuoted.M20261221130000GrantRelayAccess;
using RelayUncatalogued = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayUncatalogued.M20261221130100GrantRelayAccess;

/// <summary>
/// Runs an application's migrations that call <c>Create.RelayAccess</c> and <c>Delete.RelayAccess</c> on PostgreSQL,
/// after Cairn's own (ADR 0007).
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class RelayAccessTests(PostgreSqlContainerFixture postgres)
{
    private const string Role = RelayAll.Role;

    // What the relay's role may do with what it needs, apart from the journal tables.
    private const string Shared =
        """
        SELECT string_agg(name || '=' || granted::text, ',' ORDER BY name)
        FROM (VALUES
            ('aggregates', has_table_privilege($1, 'journals.aggregates', 'SELECT')),
            ('checkpoints.delete', has_table_privilege($1, 'relays.checkpoints', 'DELETE')),
            ('checkpoints.insert', has_table_privilege($1, 'relays.checkpoints', 'INSERT')),
            ('checkpoints.select', has_table_privilege($1, 'relays.checkpoints', 'SELECT')),
            ('checkpoints.update', has_table_privilege($1, 'relays.checkpoints', 'UPDATE')),
            ('journals', has_schema_privilege($1, 'journals', 'USAGE')),
            ('journals.create', has_schema_privilege($1, 'journals', 'CREATE')),
            ('relays', has_schema_privilege($1, 'relays', 'USAGE')),
            ('relays.create', has_schema_privilege($1, 'relays', 'CREATE')),
            ('schema_version', has_table_privilege($1, 'journals.schema_version', 'SELECT'))) AS privilege (name, granted)
        """;

    // What the relay's role may do on one journal table.
    private const string Table =
        """
        SELECT string_agg(name || '=' || has_table_privilege($1, 'journals.' || $2, name)::text, ',' ORDER BY name)
        FROM unnest(ARRAY['DELETE', 'INSERT', 'SELECT', 'TRUNCATE', 'UPDATE']) AS name
        """;

    private const string Granted =
        "aggregates=true,checkpoints.delete=false,checkpoints.insert=true,checkpoints.select=true,"
        + "checkpoints.update=true,journals=true,journals.create=false,relays=true,relays.create=false,"
        + "schema_version=true";

    private const string NothingShared =
        "aggregates=false,checkpoints.delete=false,checkpoints.insert=false,checkpoints.select=false,"
        + "checkpoints.update=false,journals=false,journals.create=false,relays=false,relays.create=false,"
        + "schema_version=false";

    private const string ReadOnly = "DELETE=false,INSERT=false,SELECT=true,TRUNCATE=false,UPDATE=false";

    private const string Nothing = "DELETE=false,INSERT=false,SELECT=false,TRUNCATE=false,UPDATE=false";

    // Roles belong to the server, so tests share them. The name is a literal here, escaped by hand.
    private const string EnsureQuotedRole =
        """
        DO $$
        BEGIN
            CREATE ROLE "Quoted'Relay""Reader" NOLOGIN;
        EXCEPTION WHEN duplicate_object OR unique_violation THEN NULL;
        END
        $$
        """;

    private static readonly string All = typeof(RelayAll).Namespace!;

    /// <summary>
    /// <c>Create.RelayAccess(role)</c>, run twice, grants the role <c>SELECT</c> on every catalogued journal table and
    /// no more, and what it needs besides: the catalog, the version view, the checkpoints, and the schemas.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTablesWhenGrantingTheRelayEveryTypeThenGrantsOnlyWhatItNeeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("relay_access_all", cancellationToken);

        database.MigrateApplicationUp(All);

        Assert.Equal(Granted, await database.ScalarAsync<string>(Shared, cancellationToken, Role));
        Assert.Equal(ReadOnly, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_order"));
        Assert.Equal(ReadOnly, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_invoice"));
    }

    /// <summary>
    /// <c>Create.RelayAccess(role, aggregateTypes)</c> grants only the listed aggregate types' journal tables.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenJournalTablesWhenGrantingTheRelayOneTypeThenGrantsOnlyItsTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("relay_access_per_type", cancellationToken);

        database.MigrateApplicationUp(typeof(RelayPerType).Namespace!);

        Assert.Equal(Granted, await database.ScalarAsync<string>(Shared, cancellationToken, Role));
        Assert.Equal(ReadOnly, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_order"));
        Assert.Equal(Nothing, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_invoice"));
    }

    /// <summary>
    /// An aggregate type that isn't catalogued fails, naming it, and grants nothing, not even the listed types that
    /// are.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUncataloguedTypeWhenGrantingTheRelayThenFailsNamingItAndGrantsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("relay_access_uncatalogued", cancellationToken);
        var application = typeof(RelayUncatalogued).Namespace!;
        database.MigrateApplicationUp(application, 20261221130000);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(application));

        var message = FindError(exception).Message;
        Assert.Contains("'sales.refund'", message, StringComparison.Ordinal);
        Assert.DoesNotContain("'sales.order'", message, StringComparison.Ordinal);
        Assert.Equal(NothingShared, await database.ScalarAsync<string>(Shared, cancellationToken, Role));
        Assert.Equal(Nothing, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_order"));
    }

    /// <summary>
    /// <c>Delete.RelayAccess</c> revokes everything <c>Create.RelayAccess</c> granted.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenGrantedRelayWhenMigratingTheApplicationDownThenRevokesEverything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("relay_access_down", cancellationToken);
        database.MigrateApplicationUp(All);

        database.MigrateApplicationDown(All, 20261221130000);

        Assert.Equal(NothingShared, await database.ScalarAsync<string>(Shared, cancellationToken, Role));
        Assert.Equal(Nothing, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_order"));
        Assert.Equal(Nothing, await database.ScalarAsync<string>(Table, cancellationToken, Role, "sales_invoice"));
    }

    /// <summary>
    /// A role whose name needs quoting is granted and revoked under its own name.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenQuotedRoleWhenGrantingAndRevokingTheRelayThenUsesItsName()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync("relay_access_quoted", cancellationToken);
        await database.ScalarAsync<object>(EnsureQuotedRole, cancellationToken);
        var application = typeof(RelayQuoted).Namespace!;

        database.MigrateApplicationUp(application);
        var granted = await database.ScalarAsync<string>(Table, cancellationToken, RelayQuoted.Role, "sales_order");
        database.MigrateApplicationDown(application, 0);

        Assert.Equal(ReadOnly, granted);
        Assert.False(await database.ScalarAsync<bool>(
            "SELECT has_schema_privilege($1, 'relays', 'USAGE')",
            cancellationToken,
            RelayQuoted.Role));
    }

    /// <summary>
    /// Granting the relay before Cairn's migrations have created the <c>relays</c> schema fails, saying so, and grants
    /// nothing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoRelaysSchemaWhenGrantingTheRelayThenFailsAndGrantsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "relay_access_no_schema", cancellationToken);
        await database.EnsureRoleAsync(Role, cancellationToken);
        database.MigrateCairnUp(20261223131742);

        var exception = Assert.ThrowsAny<Exception>(() => database.MigrateApplicationUp(All));

        Assert.Contains("relays", FindError(exception).Message, StringComparison.Ordinal);
        Assert.False(await database.ScalarAsync<bool>(
            "SELECT has_schema_privilege($1, 'journals', 'USAGE')",
            cancellationToken,
            Role));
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

    private async Task<JournalDatabase> CreateAsync(string name, CancellationToken cancellationToken)
    {
        var database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await database.EnsureRoleAsync(Role, cancellationToken);
        database.MigrateCairnUp();
        return database;
    }
}
