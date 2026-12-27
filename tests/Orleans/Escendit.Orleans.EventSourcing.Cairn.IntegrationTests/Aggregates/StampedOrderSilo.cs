// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Sales;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.Stamps;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>
/// A silo with the <c>sales.stamped_order</c> aggregate, under a log-consistency provider: an aggregate whose state
/// records its events' metadata, and whose <c>Apply</c> the Cairn source generator writes.
/// </summary>
public sealed class StampedOrderSilo : IAsyncDisposable
{
    private static readonly string Applications = typeof(M20261227100000CreateStampedOrderJournal).Namespace!;

    private readonly JournalDatabase? _database;
    private readonly NpgsqlDataSource? _siloDataSource;

    private StampedOrderSilo(InProcessTestCluster cluster, JournalDatabase? database, NpgsqlDataSource? siloDataSource)
    {
        Cluster = cluster;
        _database = database;
        _siloDataSource = siloDataSource;
    }

    /// <summary>
    /// Gets the cluster.
    /// </summary>
    /// <value>The cluster.</value>
    public InProcessTestCluster Cluster { get; }

    /// <summary>
    /// Starts a silo.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="provider">The log-consistency provider registered as <c>Journal</c>.</param>
    /// <param name="database">The name of the silo's journal database, unique to the test.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The silo, started.</returns>
    public static async Task<StampedOrderSilo> StartAsync(
        PostgreSqlContainerFixture postgres,
        JournalProvider provider,
        string database,
        CancellationToken cancellationToken)
    {
        JournalDatabase? journal = null;
        NpgsqlDataSource? siloDataSource = null;
        if (provider != JournalProvider.LogStorage)
        {
            journal = await JournalDatabase.CreateAsync(postgres, database, cancellationToken);
            await journal.EnsureRoleAsync(M20261221130000CreateSalesOrderJournal.Role, cancellationToken);
            journal.MigrateCairnUp();
            journal.MigrateApplicationUp(Applications);
            siloDataSource = JournalStoreDatabase.CreateSiloRoleDataSource(journal);
        }

        var snapshots = provider == JournalProvider.CustomStorageWithSnapshots;
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) => ConfigureSilo(silo, siloDataSource, snapshots));
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return new StampedOrderSilo(cluster, journal, siloDataSource);
    }

    /// <summary>
    /// Gets an order grain.
    /// </summary>
    /// <param name="key">The grain key.</param>
    /// <returns>The grain.</returns>
    public IStampedOrderGrain Order(string key) => Cluster.Client.GetGrain<IStampedOrderGrain>(key);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Cluster.DisposeAsync();
        if (_siloDataSource is not null)
        {
            await _siloDataSource.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private static void ConfigureSilo(ISiloBuilder silo, NpgsqlDataSource? siloDataSource, bool snapshots)
    {
        if (siloDataSource is null)
        {
            silo.AddLogStorageBasedLogConsistencyProvider(StampedOrderGrain.ProviderName);
            silo.AddMemoryGrainStorageAsDefault();
        }
        else
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(StampedOrderGrain.ProviderName);
            silo.Services.AddSingleton(siloDataSource).AddCairnPostgreSqlJournal();
        }

        silo.Services
            .AddSingleton<TimeProvider>(new FixedTimeProvider(AggregateSilo.Now))
            .AddSingleton<IJournalEventIdGenerator>(new SequentialJournalEventIdGenerator())
            .AddJournalAggregate<StampedOrderGrain>(snapshots
                ? aggregate => StampedOrderRegistration.ConfigureWithSnapshots(aggregate, AggregateSilo.SnapshotEvery)
                : StampedOrderRegistration.Configure);
        silo.AddEventJournal(options => options.Source = AggregateSilo.Source);
    }
}
