// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>
/// A PostgreSQL server with the journal of <c>bench.ledger</c>, migrated as an application migrates it, and the
/// journal store on it.
/// </summary>
public sealed class BenchmarkJournal : IAsyncDisposable
{
    private readonly PostgreSqlServer _server;
    private readonly NpgsqlDataSource _ownerDataSource;
    private readonly ServiceProvider _services;
    private readonly List<ServiceProvider> _siloServices = [];

    private BenchmarkJournal(PostgreSqlServer server, NpgsqlDataSource ownerDataSource, ServiceProvider services)
    {
        _server = server;
        _ownerDataSource = ownerDataSource;
        _services = services;
        SiloDataSource = CreateSiloRoleDataSource(server.ConnectionString);
    }

    /// <summary>
    /// Gets a data source whose connections act as the silo's role, which has only <c>SELECT</c> and <c>INSERT</c> on
    /// the journal, as in production.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource SiloDataSource { get; }

    /// <summary>
    /// Gets the journal store, as the database owner: to seed streams outside the measured code.
    /// </summary>
    /// <value>The store.</value>
    public IJournalStore Store => _services.GetRequiredService<IJournalStore>();

    /// <summary>
    /// Gets the snapshot store, as the database owner: to seed snapshots outside the measured code.
    /// </summary>
    /// <value>The store.</value>
    public IJournalSnapshotStore SnapshotStore => _services.GetRequiredService<IJournalSnapshotStore>();

    /// <summary>
    /// Starts a PostgreSQL server, and migrates Cairn's journal and the <c>bench.ledger</c> table on it.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The journal.</returns>
    public static async Task<BenchmarkJournal> StartAsync(CancellationToken cancellationToken)
    {
        var server = await PostgreSqlServer.StartAsync(cancellationToken);
        try
        {
            await using (var dataSource = NpgsqlDataSource.Create(server.ConnectionString))
            await using (var command = dataSource.CreateCommand(
                $"CREATE ROLE {M20261222120000CreateLedgerJournal.Role} NOLOGIN"))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            Migrate(server.ConnectionString);
            var owner = NpgsqlDataSource.Create(server.ConnectionString);
            var services = new ServiceCollection()
                .AddSingleton(owner)
                .AddCairnPostgreSqlJournal()
                .BuildServiceProvider();
            return new BenchmarkJournal(server, owner, services);
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Runs a statement as the database owner, outside the measured code, such as to delete every snapshot.
    /// </summary>
    /// <param name="sql">The statement, with no parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the statement has run.</returns>
    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = _ownerDataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Creates a snapshot store on <see cref="SiloDataSource"/>, as the silo's role.
    /// </summary>
    /// <returns>The store. It lives as long as the journal.</returns>
    public IJournalSnapshotStore CreateSiloSnapshotStore() => (IJournalSnapshotStore)CreateSiloStore();

    /// <summary>
    /// Creates a journal store on <see cref="SiloDataSource"/>, as the silo's role.
    /// </summary>
    /// <returns>The store. It lives as long as the journal.</returns>
    public IJournalStore CreateSiloStore()
    {
        var services = new ServiceCollection()
            .AddSingleton(SiloDataSource)
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();
        _siloServices.Add(services);
        return services.GetRequiredService<IJournalStore>();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var services in _siloServices)
        {
            await services.DisposeAsync();
        }

        await _services.DisposeAsync();
        await SiloDataSource.DisposeAsync();
        await _ownerDataSource.DisposeAsync();
        await _server.DisposeAsync();
    }

    private static void Migrate(string connectionString)
    {
        Run(new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(connectionString)
                .AddCairnJournal()));
        Run(new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(connectionString)
                .WithMigrationsIn(typeof(M20261222120000CreateLedgerJournal).Assembly))
            .Configure<TypeFilterOptions>(options =>
                options.Namespace = typeof(M20261222120000CreateLedgerJournal).Namespace));
    }

    private static void Run(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMigrationRunner>().MigrateUp();
    }

    private static NpgsqlDataSource CreateSiloRoleDataSource(string connectionString)
    {
        const string setRole = $"SET ROLE {M20261222120000CreateLedgerJournal.Role}";
        return new NpgsqlDataSourceBuilder(connectionString)
            .UsePhysicalConnectionInitializer(
                connection =>
                {
                    using var command = new NpgsqlCommand(setRole, connection);
                    command.ExecuteNonQuery();
                },
                async connection =>
                {
                    await using var command = new NpgsqlCommand(setRole, connection);
                    await command.ExecuteNonQueryAsync();
                })
            .Build();
    }
}
