// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;

using System.Net;
using System.Net.Sockets;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;
using static Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL.JournalStoreDatabase;

/// <summary>
/// Tests the PostgreSQL journal validator on PostgreSQL, connected as the silo's role, which the <c>Sales</c>
/// application grants <c>sales.order</c> but not <c>sales.invoice</c>. Each test has a database of its own, which the
/// owner breaks before the validator runs.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class PostgreSqlJournalValidatorTests(PostgreSqlContainerFixture postgres)
{
    private const string Order = "sales.order";
    private const string Invoice = "sales.invoice";
    private const string Role = M20261221130000CreateSalesOrderJournal.Role;

    /// <summary>
    /// Gets changes that take from <c>sales.order</c> something the store needs, the database name for each, and
    /// what the finding must name.
    /// </summary>
    /// <value>The change, the database name, and the text the finding names.</value>
    public static TheoryData<string, string, string> MissingForTheAggregate { get; } = new()
    {
        { "DROP TABLE journals.sales_order", "validator_no_table", "doesn't exist" },
        { "DELETE FROM journals.aggregates WHERE aggregate_type = 'sales.order'", "validator_no_row", "catalog" },
        {
            "UPDATE journals.aggregates SET table_name = 'sales_order_old' WHERE aggregate_type = 'sales.order'",
            "validator_other_row",
            "sales_order_old"
        },
        { "ALTER TABLE journals.sales_order DROP COLUMN tracestate", "validator_no_column", "tracestate" },
        { $"REVOKE INSERT ON journals.sales_order FROM {Role}", "validator_no_insert", "INSERT" },
        { $"REVOKE SELECT ON journals.sales_order FROM {Role}", "validator_no_select", "SELECT" },
        { $"REVOKE USAGE ON SCHEMA journals FROM {Role}", "validator_no_schema_usage", "schema journals" },
    };

    /// <summary>
    /// Gets changes that give the role more on <c>sales.order</c> than the store needs, the database name for each,
    /// and the right the finding must name.
    /// </summary>
    /// <value>The change, the database name, and the right the finding names.</value>
    public static TheoryData<string, string, string> ExcessForTheAggregate { get; } = new()
    {
        { $"GRANT UPDATE ON journals.sales_order TO {Role}", "validator_update", "UPDATE" },
        { $"GRANT DELETE ON journals.sales_order TO {Role}", "validator_delete", "DELETE" },
        { $"GRANT TRUNCATE ON journals.sales_order TO {Role}", "validator_truncate", "TRUNCATE" },
        { $"ALTER TABLE journals.sales_order OWNER TO {Role}", "validator_owner", "owns" },
        {
            // A member that doesn't inherit the owner's rights can still SET ROLE to it, and so delete events.
            "DO $$ BEGIN IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'validator_table_owner') "
            + "THEN CREATE ROLE validator_table_owner; END IF; END $$; "
            + "ALTER TABLE journals.sales_order OWNER TO validator_table_owner; "
            + $"GRANT validator_table_owner TO {Role} WITH INHERIT FALSE, SET TRUE",
            "validator_owner_member",
            "owns"
        },
    };

    /// <summary>
    /// Gets changes that take from <c>snapshots.sales_order</c> something the snapshot store needs, the database name
    /// for each, and what the finding must name.
    /// </summary>
    /// <value>The change, the database name, and the text the finding names.</value>
    public static TheoryData<string, string, string> MissingForTheSnapshots { get; } = new()
    {
        { "DROP TABLE snapshots.sales_order", "validator_no_snapshot_table", "doesn't exist" },
        { "ALTER TABLE snapshots.sales_order DROP COLUMN state_hash", "validator_no_snapshot_column", "state_hash" },
        { $"REVOKE UPDATE ON snapshots.sales_order FROM {Role}", "validator_no_snapshot_update", "UPDATE" },
        { $"REVOKE INSERT ON snapshots.sales_order FROM {Role}", "validator_no_snapshot_insert", "INSERT" },
        { $"REVOKE SELECT ON snapshots.sales_order FROM {Role}", "validator_no_snapshot_select", "SELECT" },
        { $"REVOKE USAGE ON SCHEMA snapshots FROM {Role}", "validator_no_snapshot_usage", "schema snapshots" },
    };

    /// <summary>
    /// Gets changes that give the role more on <c>snapshots.sales_order</c> than the snapshot store needs, the
    /// database name for each, and the right the finding must name.
    /// </summary>
    /// <value>The change, the database name, and the right the finding names.</value>
    public static TheoryData<string, string, string> ExcessForTheSnapshots { get; } = new()
    {
        { $"GRANT DELETE ON snapshots.sales_order TO {Role}", "validator_snapshot_delete", "DELETE" },
        { $"GRANT TRUNCATE ON snapshots.sales_order TO {Role}", "validator_snapshot_truncate", "TRUNCATE" },
        { $"ALTER TABLE snapshots.sales_order OWNER TO {Role}", "validator_snapshot_owner", "owns" },
    };

    /// <summary>
    /// Gets changes that leave the schema version unreadable or too old for the store, the database name for each,
    /// and what the finding must name.
    /// </summary>
    /// <value>The change, the database name, and the text the finding names.</value>
    public static TheoryData<string, string, string> MissingForTheSchema { get; } = new()
    {
        {
            "CREATE OR REPLACE VIEW journals.schema_version AS SELECT 20261221120000::bigint AS version",
            "validator_old_version",
            "20261221120000"
        },
        { $"REVOKE SELECT ON journals.schema_version FROM {Role}", "validator_no_version_grant", "schema_version" },
    };

    /// <summary>
    /// On a migrated database, the granted aggregate type has nothing missing; only the catalog's other aggregate
    /// type, which this build doesn't register, is reported.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenValidatingTheGrantedAggregateThenFindsOnlyTheUnknownOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_valid", cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Equal(Invoice, finding.AggregateType);
        Assert.Equal(JournalFindingKind.UnknownAggregate, finding.Kind);
    }

    /// <summary>
    /// An aggregate type whose table the role wasn't granted is missing the rights the store needs.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUngrantedTableWhenValidatingThenFindsTheMissingRights()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_ungranted", cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order, Invoice], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Equal(Invoice, finding.AggregateType);
        Assert.Equal(JournalFindingKind.Missing, finding.Kind);
        Assert.Contains("INSERT", finding.Message, StringComparison.Ordinal);
        Assert.Contains("SELECT", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With something the store needs taken from <c>sales.order</c>, the validator reports it, for that aggregate
    /// type, as missing.
    /// </summary>
    /// <param name="breakTheJournal">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="named">The text the finding names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(MissingForTheAggregate))]
    public async Task GivenSomethingMissingWhenValidatingThenFindsItForTheAggregate(
        string breakTheJournal,
        string databaseName,
        string named)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheJournal, cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order, Invoice], cancellationToken);

        var finding = Assert.Single(findings, finding => finding.AggregateType == Order);
        Assert.Equal(JournalFindingKind.Missing, finding.Kind);
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With more rights on <c>sales.order</c> than the store needs, the validator reports each of them as excess.
    /// </summary>
    /// <param name="grant">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="right">The right the finding names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(ExcessForTheAggregate))]
    public async Task GivenExcessRightWhenValidatingThenFindsItForTheAggregate(
        string grant,
        string databaseName,
        string right)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(grant, cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        var finding = Assert.Single(findings, finding => finding.AggregateType == Order);
        Assert.Equal(JournalFindingKind.ExcessPrivilege, finding.Kind);
        Assert.Contains(right, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With the schema version unreadable or older than the store needs, the validator reports it once, for the
    /// whole journal.
    /// </summary>
    /// <param name="breakTheSchema">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="named">The text the finding names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(MissingForTheSchema))]
    public async Task GivenSchemaVersionProblemWhenValidatingThenFindsItForTheJournal(
        string breakTheSchema,
        string databaseName,
        string named)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheSchema, cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order, Invoice], cancellationToken);

        var finding = Assert.Single(findings, finding => finding.AggregateType is null);
        Assert.Equal(JournalFindingKind.Missing, finding.Kind);
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With Cairn migrated down to before the version view, the schema is too old for the store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCairnMigratedDownWhenValidatingThenFindsTheSchemaTooOld()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_migrated_down", cancellationToken);
        database.MigrateCairnDown(20261221120000);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        var finding = Assert.Single(findings, finding => finding.AggregateType is null);
        Assert.Equal(JournalFindingKind.Missing, finding.Kind);
        Assert.Contains("20261224100100", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A schema newer than the store needs is fine.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNewerSchemaVersionWhenValidatingThenFindsNothingForTheJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_new_version", cancellationToken);
        await database.ScalarAsync<object>(
            "CREATE OR REPLACE VIEW journals.schema_version AS SELECT 99991231235959::bigint AS version",
            cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        Assert.DoesNotContain(findings, finding => finding.AggregateType is null);
    }

    /// <summary>
    /// On a database Cairn's migrations never ran on, the schema and the aggregate type's table are missing.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUnmigratedDatabaseWhenValidatingThenFindsTheSchemaAndTableMissing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "validator_unmigrated", cancellationToken);
        await database.EnsureRoleAsync(Role, cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        Assert.All(findings, finding => Assert.Equal(JournalFindingKind.Missing, finding.Kind));
        Assert.Contains(findings, finding => finding.AggregateType is null);
        Assert.Contains(findings, finding => finding.AggregateType == Order);
    }

    /// <summary>
    /// A superuser has every right, so the validator reports it once, for the whole journal, and nothing per table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSuperuserWhenValidatingThenFindsItOnceForTheJournal()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_superuser", cancellationToken);
        await using var services = CreateServices(database.DataSource);

        var findings = await services.GetRequiredService<IJournalValidator>()
            .ValidateAsync([Order, Invoice], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Null(finding.AggregateType);
        Assert.Equal(JournalFindingKind.ExcessPrivilege, finding.Kind);
        Assert.Contains("superuser", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A database that refuses the connection is unavailable, which the silo may retry.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenClosedPortWhenValidatingThenThrowsJournalUnavailableException()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Host = IPAddress.Loopback.ToString(),
            Port = ClosedPort(),
            Timeout = 5,
        };
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var services = CreateServices(dataSource);

        var exception = await Assert.ThrowsAsync<JournalUnavailableException>(
            () => services.GetRequiredService<IJournalValidator>().ValidateAsync([Order], cancellationToken));

        Assert.IsType<NpgsqlException>(exception.InnerException, exactMatch: false);
    }

    /// <summary>
    /// A database that doesn't exist won't appear by retrying, so the error passes through as it is.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMissingDatabaseWhenValidatingThenThrowsThePostgresError()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = "validator_missing_database",
        };
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var services = CreateServices(dataSource);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => services.GetRequiredService<IJournalValidator>().ValidateAsync([Order], cancellationToken));

        Assert.Equal(PostgresErrorCodes.InvalidCatalogName, exception.SqlState);
    }

    /// <summary>
    /// On a migrated database, the granted aggregate type's snapshot table can serve the snapshot store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenMigratedDatabaseWhenValidatingSnapshotsThenFindsNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_snapshots_valid", cancellationToken);

        var findings = await ValidateSnapshotsAsSiloRoleAsync(database, [Order], cancellationToken);

        Assert.Empty(findings);
    }

    /// <summary>
    /// An aggregate type whose snapshot table the role wasn't granted is missing the rights the snapshot store
    /// needs.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUngrantedSnapshotTableWhenValidatingSnapshotsThenFindsTheMissingRights()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_snapshots_ungranted", cancellationToken);

        var findings = await ValidateSnapshotsAsSiloRoleAsync(database, [Order, Invoice], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Equal((Invoice, JournalFindingKind.Missing), (finding.AggregateType, finding.Kind));
        Assert.Contains("SELECT, INSERT, UPDATE", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With something the snapshot store needs taken from <c>snapshots.sales_order</c>, the validator reports it, for
    /// that aggregate type, as missing.
    /// </summary>
    /// <param name="breakTheSnapshots">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="named">The text the finding names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(MissingForTheSnapshots))]
    public async Task GivenSomethingMissingWhenValidatingSnapshotsThenFindsItForTheAggregate(
        string breakTheSnapshots,
        string databaseName,
        string named)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheSnapshots, cancellationToken);

        var findings = await ValidateSnapshotsAsSiloRoleAsync(database, [Order], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Equal((Order, JournalFindingKind.Missing), (finding.AggregateType, finding.Kind));
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With more rights on <c>snapshots.sales_order</c> than the snapshot store needs, the validator reports them as
    /// excess.
    /// </summary>
    /// <param name="grant">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="right">The right the finding names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(ExcessForTheSnapshots))]
    public async Task GivenExcessRightWhenValidatingSnapshotsThenFindsItForTheAggregate(
        string grant,
        string databaseName,
        string right)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(grant, cancellationToken);

        var findings = await ValidateSnapshotsAsSiloRoleAsync(database, [Order], cancellationToken);

        var finding = Assert.Single(findings);
        Assert.Equal((Order, JournalFindingKind.ExcessPrivilege), (finding.AggregateType, finding.Kind));
        Assert.Contains(right, finding.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The journal's checks don't look at snapshot tables: a broken snapshot table is the snapshot validator's to
    /// report, for the aggregate types that take snapshots.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenABrokenSnapshotTableWhenValidatingTheJournalThenFindsNothingForIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MigrateAsync(postgres, "validator_journal_ignores_snapshots", cancellationToken);
        await database.ScalarAsync<object>("DROP TABLE snapshots.sales_order", cancellationToken);

        var findings = await ValidateAsSiloRoleAsync(database, [Order], cancellationToken);

        Assert.DoesNotContain(findings, finding => finding.AggregateType == Order);
    }

    private static async Task<IReadOnlyList<JournalValidationFinding>> ValidateSnapshotsAsSiloRoleAsync(
        JournalDatabase database,
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        await using var dataSource = CreateSiloRoleDataSource(database);
        await using var services = CreateServices(dataSource);
        return await services.GetRequiredService<IJournalSnapshotValidator>()
            .ValidateSnapshotsAsync(aggregateTypes, cancellationToken);
    }

    private static async Task<IReadOnlyList<JournalValidationFinding>> ValidateAsSiloRoleAsync(
        JournalDatabase database,
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken)
    {
        await using var dataSource = CreateSiloRoleDataSource(database);
        await using var services = CreateServices(dataSource);
        return await services.GetRequiredService<IJournalValidator>().ValidateAsync(aggregateTypes, cancellationToken);
    }

    // A port that was free a moment ago and has nothing listening on it now.
    private static int ClosedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
