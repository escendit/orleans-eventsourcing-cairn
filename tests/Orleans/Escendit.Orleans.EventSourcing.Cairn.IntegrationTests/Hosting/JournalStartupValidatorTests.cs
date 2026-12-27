// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Hosting;

using System.Net;
using System.Net.Sockets;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;
using Xunit;

/// <summary>
/// Starts a silo on <c>Microsoft.Orleans.TestingHost</c> with journal aggregates registered: a misconfigured silo
/// never becomes active, and a correct one does. Under <c>CustomStorage</c>, the silo's journal is a database of its
/// own, which it reaches as the role the migrations grant, and which the owner breaks before the silo starts.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalStartupValidatorTests(PostgreSqlContainerFixture postgres)
{
    private const string Role = M20261221130000CreateSalesOrderJournal.Role;

    // The catalog row of the Sales application's other aggregate type, which these silos don't register.
    private const string DeleteInvoiceRow = "DELETE FROM journals.aggregates WHERE aggregate_type = 'sales.invoice'";

    /// <summary>
    /// Gets changes that take from <c>sales.order</c> something the store needs, the database name for each, and
    /// what the error must name.
    /// </summary>
    /// <value>The change, the database name, and the text the error names.</value>
    public static TheoryData<string, string, string> MissingForTheAggregate { get; } = new()
    {
        { "DROP TABLE journals.sales_order", "startup_no_table", "doesn't exist" },
        { "DELETE FROM journals.aggregates WHERE aggregate_type = 'sales.order'", "startup_no_row", "catalog" },
        { "ALTER TABLE journals.sales_order DROP COLUMN tracestate", "startup_no_column", "tracestate" },
        { $"REVOKE INSERT ON journals.sales_order FROM {Role}", "startup_no_insert", "INSERT" },
    };

    /// <summary>
    /// Gets each privilege check, the database name for it, and the health a silo whose role has excess rights
    /// reports, or <see langword="null"/> when it doesn't start.
    /// </summary>
    /// <value>The privilege check, the database name, and the health.</value>
    public static TheoryData<JournalPrivilegeCheck, string, HealthStatus?> PrivilegeChecks { get; } = new()
    {
        { JournalPrivilegeCheck.Off, "startup_excess_off", HealthStatus.Healthy },
        { JournalPrivilegeCheck.Warn, "startup_excess_warn", HealthStatus.Degraded },
        { JournalPrivilegeCheck.Fail, "startup_excess_fail", null },
    };

    /// <summary>
    /// A silo whose <c>sales.order</c> aggregate misses an event and an upcaster fails to start, and the error names
    /// the aggregate type and both problems.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnIncompleteRegistrationWhenTheSiloStartsThenTheStartFailsNamingEveryProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) => silo.Services.AddJournalAggregate<SalesOrderGrain>(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)));
        await using var cluster = builder.Build();

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => cluster.DeployAsync(cancellationToken));

        var messages = string.Join(Environment.NewLine, Chain(exception).Select(inner => inner.Message));
        Assert.Contains("'sales.order'", messages, StringComparison.Ordinal);
        Assert.Contains($"the event type {typeof(OrderLineAdded)} isn't registered", messages, StringComparison.Ordinal);
        Assert.Contains("no upcaster path from 'com.example.sales.order.placed.v1'", messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo with a complete registration starts, and its grain activates; here under <c>LogStorage</c>, where the
    /// registry isn't used but the checks still run.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACompleteRegistrationWhenTheSiloStartsThenTheGrainActivates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddLogStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.AddMemoryGrainStorageAsDefault();
            silo.Services.AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure);
        });
        await using var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);

        var placed = await cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-startup").IsPlaced(cancellationToken);

        Assert.False(placed);
    }

    /// <summary>
    /// A silo whose journal can serve it starts, reports itself healthy, and its grain stores events.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenHealthyJournalWhenTheSiloStartsThenItIsHealthyAndTheGrainStoresEvents()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, "startup_healthy", cancellationToken);
        await database.ScalarAsync<object>(DeleteInvoiceRow, cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(dataSource);
        await cluster.DeployAsync(cancellationToken);

        var order = cluster.Client.GetGrain<ISalesOrderGrain>("org-01/order-startup");
        JournalRequestContext.SetActor("app_user", "user-01");
        await order.Place(10m, "EUR", cancellationToken);

        Assert.True(await order.IsPlaced(cancellationToken));
        Assert.Equal(HealthStatus.Healthy, (await CheckJournalHealthAsync(cluster, cancellationToken)).Status);
    }

    /// <summary>
    /// A silo whose journal has an aggregate type the silo doesn't register starts, and reports itself degraded,
    /// naming it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUnknownAggregateInTheJournalWhenTheSiloStartsThenItIsDegradedNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, "startup_unknown", cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(dataSource);
        await cluster.DeployAsync(cancellationToken);

        var health = await CheckJournalHealthAsync(cluster, cancellationToken);

        Assert.Equal(HealthStatus.Degraded, health.Status);
        Assert.Contains("'sales.invoice'", health.Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo whose journal misses something the store needs fails to start, naming the aggregate type and what's
    /// missing.
    /// </summary>
    /// <param name="breakTheJournal">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="named">The text the error names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(MissingForTheAggregate))]
    public async Task GivenSomethingMissingWhenTheSiloStartsThenTheStartFailsNamingIt(
        string breakTheJournal,
        string databaseName,
        string named)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheJournal, cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(dataSource);

        var messages = await StartFailureAsync(cluster, cancellationToken);

        Assert.Contains("'sales.order'", messages, StringComparison.Ordinal);
        Assert.Contains(named, messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo whose <c>sales.order</c> aggregate takes snapshots fails to start when its snapshot table can't serve
    /// the snapshot store, naming the aggregate type and what's missing: it never runs without its snapshots.
    /// </summary>
    /// <param name="breakTheSnapshots">The change, run by the owner.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="named">The text the error names.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("DROP TABLE snapshots.sales_order", "startup_no_snapshot_table", "doesn't exist")]
    [InlineData($"REVOKE UPDATE ON snapshots.sales_order FROM {Role}", "startup_no_snapshot_update", "UPDATE")]
    public async Task GivenSnapshotsAndSomethingMissingWhenTheSiloStartsThenTheStartFailsNamingIt(
        string breakTheSnapshots,
        string databaseName,
        string named)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(breakTheSnapshots, cancellationToken);
        await database.ScalarAsync<object>(DeleteInvoiceRow, cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(
            dataSource,
            aggregate: aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 10));
        var messages = await StartFailureAsync(cluster, cancellationToken);

        Assert.Contains("'sales.order'", messages, StringComparison.Ordinal);
        Assert.Contains("snapshots.sales_order", messages, StringComparison.Ordinal);
        Assert.Contains(named, messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo whose <c>sales.order</c> aggregate takes snapshots starts healthy on a migrated journal.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotsAndAHealthyJournalWhenTheSiloStartsThenItIsHealthy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, "startup_snapshots", cancellationToken);
        await database.ScalarAsync<object>(DeleteInvoiceRow, cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(
            dataSource,
            aggregate: aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 10));

        await cluster.DeployAsync(cancellationToken);

        Assert.Equal(HealthStatus.Healthy, (await CheckJournalHealthAsync(cluster, cancellationToken)).Status);
    }

    /// <summary>
    /// A silo whose journal has Cairn's schema from before the version the store needs fails to start, naming that
    /// version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenOldSchemaWhenTheSiloStartsThenTheStartFailsNamingTheVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, "startup_old_schema", cancellationToken);
        database.MigrateCairnDown(20261221120000);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(dataSource);

        var messages = await StartFailureAsync(cluster, cancellationToken);

        Assert.Contains("20261224100000", messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo whose role has <c>UPDATE</c>, <c>DELETE</c>, and <c>TRUNCATE</c> on its journal table starts healthy
    /// under <see cref="JournalPrivilegeCheck.Off"/>, starts degraded, naming the rights, under
    /// <see cref="JournalPrivilegeCheck.Warn"/>, and fails to start, naming them, under
    /// <see cref="JournalPrivilegeCheck.Fail"/>.
    /// </summary>
    /// <param name="privilegeCheck">The privilege check.</param>
    /// <param name="databaseName">The database name.</param>
    /// <param name="health">The health the silo reports, or <see langword="null"/> when it doesn't start.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [MemberData(nameof(PrivilegeChecks))]
    public async Task GivenExcessRightsWhenTheSiloStartsThenFollowsThePrivilegeCheck(
        JournalPrivilegeCheck privilegeCheck,
        string databaseName,
        HealthStatus? health)
    {
        const string rights = "UPDATE, DELETE, TRUNCATE";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalStoreDatabase.MigrateAsync(postgres, databaseName, cancellationToken);
        await database.ScalarAsync<object>(DeleteInvoiceRow, cancellationToken);
        await database.ScalarAsync<object>($"GRANT {rights} ON journals.sales_order TO {Role}", cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        await using var cluster = BuildJournalCluster(dataSource, options => options.PrivilegeCheck = privilegeCheck);

        if (health is { } expected)
        {
            await cluster.DeployAsync(cancellationToken);
            var report = await CheckJournalHealthAsync(cluster, cancellationToken);
            Assert.Equal(expected, report.Status);
            Assert.Equal(expected == HealthStatus.Degraded, report.Description?.Contains(rights, StringComparison.Ordinal));
        }
        else
        {
            var messages = await StartFailureAsync(cluster, cancellationToken);
            Assert.Contains(rights, messages, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A silo under <c>CustomStorage</c> whose store comes without its <see cref="IJournalValidator"/> never becomes
    /// active, even on a journal that could serve it: a store nobody checks never takes traffic.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoreWithoutItsValidatorWhenTheSiloStartsThenTheStartFailsNamingIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database =
            await JournalStoreDatabase.MigrateAsync(postgres, "startup_no_validator", cancellationToken);
        await database.ScalarAsync<object>(DeleteInvoiceRow, cancellationToken);
        await using var dataSource = JournalStoreDatabase.CreateSiloRoleDataSource(database);
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services
                .AddSingleton(dataSource)
                .AddCairnPostgreSqlJournal()
                .RemoveAll<IJournalValidator>()
                .AddJournalAggregate<SalesOrderGrain>(SalesOrderRegistration.Configure);
            silo.AddEventJournal(options => options.Source = "/sales/order-service");
        });
        await using var cluster = builder.Build();

        var messages = await StartFailureAsync(cluster, cancellationToken);

        Assert.Contains("'sales.order'", messages, StringComparison.Ordinal);
        Assert.Contains(nameof(IJournalValidator), messages, StringComparison.Ordinal);
    }

    /// <summary>
    /// A silo whose database refuses the connection, with no time to retry, fails to start at once, saying the
    /// journal couldn't be reached.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenUnreachableDatabaseAndNoRetryWhenTheSiloStartsThenTheStartFailsAtOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Host = IPAddress.Loopback.ToString(),
            Port = ClosedPort(),
            Timeout = 5,
        };
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var cluster = BuildJournalCluster(dataSource, options => options.StartupRetryTimeout = TimeSpan.Zero);

        var messages = await StartFailureAsync(cluster, cancellationToken);

        Assert.Contains("couldn't be reached", messages, StringComparison.Ordinal);
    }

    // A one-silo cluster running sales.order under CustomStorage, on the journal behind the data source.
    private static InProcessTestCluster BuildJournalCluster(
        NpgsqlDataSource dataSource,
        Action<EventJournalOptions>? configure = null,
        Action<JournalAggregateBuilder>? aggregate = null)
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) =>
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services
                .AddSingleton(dataSource)
                .AddCairnPostgreSqlJournal()
                .AddJournalAggregate<SalesOrderGrain>(aggregate ?? SalesOrderRegistration.Configure);
            silo.AddEventJournal(options =>
            {
                options.Source = "/sales/order-service";
                configure?.Invoke(options);
            });
        });
        return builder.Build();
    }

    // The journal's entry in the silo's health report, as a probe would see it.
    private static async Task<HealthReportEntry> CheckJournalHealthAsync(
        InProcessTestCluster cluster,
        CancellationToken cancellationToken)
    {
        var report = await cluster.GetSiloServiceProvider()
            .GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(registration => registration.Tags.Contains("ready"), cancellationToken);
        return report.Entries["cairn-journal"];
    }

    // Starts the cluster, which must fail, and returns the messages of every error in the chain.
    private static async Task<string> StartFailureAsync(InProcessTestCluster cluster, CancellationToken cancellationToken)
    {
        var exception = await Assert.ThrowsAnyAsync<Exception>(() => cluster.DeployAsync(cancellationToken));
        return string.Join(Environment.NewLine, Chain(exception).Select(inner => inner.Message));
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

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        Stack<Exception> pending = new([exception]);
        while (pending.TryPop(out var current))
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }
}
