// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.Hosting;
using global::Orleans.TestingHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

/// <summary>
/// A one-silo test cluster that runs the <c>sales.order</c> aggregate under one log-consistency provider, with a fixed
/// clock and sequential event ids. Under <c>CustomStorage</c>, its journal is a database of its own, which the silo
/// reaches as the role the migrations grant.
/// </summary>
public sealed class AggregateSilo : IAsyncDisposable
{
    /// <summary>
    /// The CloudEvent source the silo's events are stored with.
    /// </summary>
    public const string Source = "/sales/order-service";

    /// <summary>
    /// How many events between snapshots, unless a test sets another: few, so a short scenario takes several.
    /// </summary>
    public const int SnapshotEvery = 2;

    /// <summary>
    /// The silo's clock: off UTC, and a tenth of a microsecond past a whole one.
    /// </summary>
    public static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(2))
        .AddTicks(1_234_567);

    /// <summary>
    /// The silo's clock as an event stores it: in UTC, in whole microseconds.
    /// </summary>
    public static readonly DateTimeOffset StoredNow = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private readonly JournalDatabase? _database;
    private readonly NpgsqlDataSource? _siloDataSource;
    private readonly ServiceProvider? _services;

    private AggregateSilo(
        InProcessTestCluster cluster,
        JournalDatabase? database,
        NpgsqlDataSource? siloDataSource,
        ServiceProvider? services)
    {
        Cluster = cluster;
        _database = database;
        _siloDataSource = siloDataSource;
        _services = services;
    }

    /// <summary>
    /// Gets the cluster.
    /// </summary>
    /// <value>The cluster.</value>
    public InProcessTestCluster Cluster { get; }

    /// <summary>
    /// Gets the silo's journal database, reached as its owner: to write and read rows in SQL, past the journal store.
    /// </summary>
    /// <value>The database.</value>
    public JournalDatabase Database =>
        _database ?? throw new InvalidOperationException("Only a CustomStorage silo has a journal.");

    /// <summary>
    /// Gets a journal store on the silo's database, as its owner: to read what the silo stored, or to append behind
    /// the grain's back as another writer would.
    /// </summary>
    /// <value>The store.</value>
    public IJournalStore Store =>
        _services?.GetRequiredService<IJournalStore>()
        ?? throw new InvalidOperationException("Only a CustomStorage silo has a journal.");

    /// <summary>
    /// Gets the silo's snapshot store, which signals every snapshot write, so a test waits for a background write.
    /// </summary>
    /// <value>The snapshot store.</value>
    /// <exception cref="InvalidOperationException">The silo takes no snapshots.</exception>
    public SignallingSnapshotStore Snapshots =>
        Cluster.GetSiloServiceProvider().GetService<IJournalSnapshotStore>() as SignallingSnapshotStore
        ?? throw new InvalidOperationException("Only a CustomStorage silo with snapshots has a snapshot store.");

    /// <summary>
    /// Starts a silo.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="provider">The log-consistency provider registered as <c>Journal</c>.</param>
    /// <param name="database">The name of the silo's journal database, unique to the test.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The silo, started.</returns>
    public static Task<AggregateSilo> StartAsync(
        PostgreSqlContainerFixture postgres,
        JournalProvider provider,
        string database,
        CancellationToken cancellationToken) =>
        StartAsync(postgres, provider, database, SnapshotEvery, cancellationToken);

    /// <summary>
    /// Starts a silo with the <c>sales.order</c> aggregate under a provider, taking snapshots every given number of
    /// events when the provider is <see cref="JournalProvider.CustomStorageWithSnapshots"/>.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="provider">The log-consistency provider.</param>
    /// <param name="database">The database name, unique to the test.</param>
    /// <param name="every">How many events between snapshots.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The silo.</returns>
    public static async Task<AggregateSilo> StartAsync(
        PostgreSqlContainerFixture postgres,
        JournalProvider provider,
        string database,
        int every,
        CancellationToken cancellationToken)
    {
        JournalDatabase? journal = null;
        NpgsqlDataSource? siloDataSource = null;
        ServiceProvider? services = null;
        var snapshots = provider == JournalProvider.CustomStorageWithSnapshots;
        if (provider != JournalProvider.LogStorage)
        {
            journal = await JournalStoreDatabase.MigrateAsync(postgres, database, cancellationToken);
            siloDataSource = JournalStoreDatabase.CreateSiloRoleDataSource(journal);
            services = JournalStoreDatabase.CreateServices(journal.DataSource);
        }

        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) => ConfigureSilo(silo, siloDataSource, snapshots, every));
        var cluster = builder.Build();
        await cluster.DeployAsync(cancellationToken);
        return new AggregateSilo(cluster, journal, siloDataSource, services);
    }

    /// <summary>
    /// Names an order's stream in <c>org-01</c>.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <returns>The stream.</returns>
    public static JournalStreamId Stream(string aggregateId) =>
        new(SalesOrderRegistration.AggregateType, "org-01", aggregateId);

    /// <summary>
    /// Gets an order grain.
    /// </summary>
    /// <param name="key">The grain key.</param>
    /// <returns>The grain.</returns>
    public ISalesOrderGrain Order(string key) => Cluster.Client.GetGrain<ISalesOrderGrain>(key);

    /// <summary>
    /// Reads a stream as the journal holds it.
    /// </summary>
    /// <param name="aggregateId">The aggregate id, in <c>org-01</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored events.</returns>
    public async Task<IReadOnlyList<RecordedJournalEvent>> ReadAsync(string aggregateId, CancellationToken cancellationToken)
    {
        List<RecordedJournalEvent> events = [];
        await foreach (var recorded in Store.ReadAsync(Stream(aggregateId), cancellationToken))
        {
            events.Add(recorded);
        }

        return events;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Cluster.DisposeAsync();
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        if (_siloDataSource is not null)
        {
            await _siloDataSource.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private static void ConfigureSilo(ISiloBuilder silo, NpgsqlDataSource? siloDataSource, bool snapshots, int every)
    {
        if (siloDataSource is null)
        {
            silo.AddLogStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.AddMemoryGrainStorageAsDefault();
        }
        else
        {
            silo.AddCustomStorageBasedLogConsistencyProvider(SalesOrderGrain.ProviderName);
            silo.Services.AddSingleton(siloDataSource).AddCairnPostgreSqlJournal();
            if (snapshots)
            {
                // Replaced after AddCairnPostgreSqlJournal, which refuses another store registered first: the
                // PostgreSQL store, signalling, still checked by the PostgreSQL validator.
                silo.Services.Replace(ServiceDescriptor.Singleton<IJournalSnapshotStore>(provider =>
                    new SignallingSnapshotStore((IJournalSnapshotStore)provider.GetRequiredService<IJournalStore>())));
            }
        }

        silo.Services
            .AddSingleton<TimeProvider>(new FixedTimeProvider(Now))
            .AddSingleton<IJournalEventIdGenerator>(new SequentialJournalEventIdGenerator())
            .AddJournalAggregate<SalesOrderGrain>(snapshots
                ? aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every)
                : SalesOrderRegistration.Configure);
        silo.AddEventJournal(options => options.Source = Source);
    }
}
