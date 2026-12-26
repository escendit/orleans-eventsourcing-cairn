// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using System.Reflection;
using System.Text.RegularExpressions;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>
/// A database of its own for one test, on the assembly's PostgreSQL server, with runners for Cairn's migrations and
/// for an application's.
/// </summary>
public sealed partial class JournalDatabase : IAsyncDisposable
{
    private JournalDatabase(string connectionString)
    {
        ConnectionString = connectionString;
        DataSource = NpgsqlDataSource.Create(connectionString);
    }

    /// <summary>
    /// Gets the connection string of the test's database.
    /// </summary>
    /// <value>The connection string.</value>
    public string ConnectionString { get; }

    /// <summary>
    /// Gets a data source for the test's database.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource DataSource { get; }

    /// <summary>
    /// Creates an empty database for one test.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="name">The database name, unique to the test. A simple identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The database.</returns>
    public static async Task<JournalDatabase> CreateAsync(
        PostgreSqlContainerFixture postgres,
        string name,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(postgres);
        if (!SimpleIdentifier().IsMatch(name))
        {
            throw new ArgumentException("A test database name must be a simple identifier.", nameof(name));
        }

        await using (var server = postgres.CreateDataSource())
        await using (var command = server.CreateCommand($"CREATE DATABASE \"{name}\""))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = name };
        return new JournalDatabase(connectionString.ConnectionString);
    }

    /// <summary>
    /// Creates a role, unless it exists. Roles belong to the server, not the database, so tests share them.
    /// </summary>
    /// <param name="role">The role name. A simple identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the role exists.</returns>
    public async Task EnsureRoleAsync(string role, CancellationToken cancellationToken)
    {
        if (!SimpleIdentifier().IsMatch(role))
        {
            throw new ArgumentException("A test role name must be a simple identifier.", nameof(role));
        }

        await using var command = DataSource.CreateCommand($"CREATE ROLE \"{role}\" NOLOGIN");
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (
            exception.SqlState is PostgresErrorCodes.DuplicateObject or PostgresErrorCodes.UniqueViolation)
        {
            // Another test created it first.
        }
    }

    /// <summary>
    /// Runs Cairn's migrations up to the latest version.
    /// </summary>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    public void MigrateCairnUp(Action<JournalMigrationOptions>? configure = null) =>
        RunCairn(configure, runner => runner.MigrateUp());

    /// <summary>
    /// Runs Cairn's migrations up to a version.
    /// </summary>
    /// <param name="version">The version to migrate up to.</param>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    public void MigrateCairnUp(long version, Action<JournalMigrationOptions>? configure = null) =>
        RunCairn(configure, runner => runner.MigrateUp(version));

    /// <summary>
    /// Runs Cairn's migrations up to the latest version, in a runner whose services are changed after Cairn's are
    /// added, such as its <see cref="RunnerOptions"/>.
    /// </summary>
    /// <param name="configureServices">Changes the runner's services.</param>
    public void MigrateCairnUp(Action<IServiceCollection> configureServices) =>
        RunCairn(configure: null, runner => runner.MigrateUp(), configureServices);

    /// <summary>
    /// Rolls Cairn's migrations back to a version.
    /// </summary>
    /// <param name="version">The version to roll back to; 0 for none.</param>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    public void MigrateCairnDown(long version, Action<JournalMigrationOptions>? configure = null) =>
        RunCairn(configure, runner => runner.MigrateDown(version));

    /// <summary>
    /// Runs an application's migrations, in one namespace of this assembly, up to the latest version. They keep
    /// FluentMigrator's default version table.
    /// </summary>
    /// <param name="migrationsNamespace">The namespace of the application's migrations.</param>
    public void MigrateApplicationUp(string migrationsNamespace) =>
        RunApplication(migrationsNamespace, runner => runner.MigrateUp());

    /// <summary>
    /// Runs an application's migrations, in one namespace of this assembly, up to a version.
    /// </summary>
    /// <param name="migrationsNamespace">The namespace of the application's migrations.</param>
    /// <param name="version">The version to migrate up to.</param>
    public void MigrateApplicationUp(string migrationsNamespace, long version) =>
        RunApplication(migrationsNamespace, runner => runner.MigrateUp(version));

    /// <summary>
    /// Runs an application's migrations, in one namespace of this assembly, up to the latest version, in a runner
    /// whose services are changed after the application's are added, such as its <see cref="RunnerOptions"/>.
    /// </summary>
    /// <param name="migrationsNamespace">The namespace of the application's migrations.</param>
    /// <param name="configureServices">Changes the runner's services.</param>
    public void MigrateApplicationUp(string migrationsNamespace, Action<IServiceCollection> configureServices) =>
        RunApplication(migrationsNamespace, runner => runner.MigrateUp(), configureServices);

    /// <summary>
    /// Rolls an application's migrations, in one namespace of this assembly, back to a version.
    /// </summary>
    /// <param name="migrationsNamespace">The namespace of the application's migrations.</param>
    /// <param name="version">The version to roll back to; 0 for none.</param>
    public void MigrateApplicationDown(string migrationsNamespace, long version) =>
        RunApplication(migrationsNamespace, runner => runner.MigrateDown(version));

    /// <summary>
    /// Runs a query that returns one value.
    /// </summary>
    /// <typeparam name="T">The value's type.</typeparam>
    /// <param name="sql">The query, with positional parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="parameters">The parameter values.</param>
    /// <returns>The value.</returns>
    public async Task<T?> ScalarAsync<T>(string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        await using var command = DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is null or DBNull ? default : (T)value;
    }

    /// <summary>
    /// Returns whether a query returns a row.
    /// </summary>
    /// <param name="sql">The query, with positional parameters.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="parameters">The parameter values.</param>
    /// <returns><see langword="true"/> if it returns a row.</returns>
    public async Task<bool> ExistsAsync(string sql, CancellationToken cancellationToken, params object[] parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        await using var command = DataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The migration runners connect with the connection string, through Npgsql's global pool, which would keep their
    /// connections to this database open after the test. They're closed here too, so the tests together don't run
    /// the server out of connections.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        await DataSource.DisposeAsync();
        await using var connection = new NpgsqlConnection(ConnectionString);
        NpgsqlConnection.ClearPool(connection);
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,62}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SimpleIdentifier();

    private static void Run(IServiceCollection services, Action<IMigrationRunner> run)
    {
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        run(scope.ServiceProvider.GetRequiredService<IMigrationRunner>());
    }

    private void RunCairn(
        Action<JournalMigrationOptions>? configure,
        Action<IMigrationRunner> run,
        Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(ConnectionString)
                .AddCairnJournal(configure));
        configureServices?.Invoke(services);
        Run(services, run);
    }

    private void RunApplication(
        string migrationsNamespace,
        Action<IMigrationRunner> run,
        Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection()
            .AddFluentMigratorCore()
            .ConfigureRunner(runner => runner
                .AddPostgres()
                .WithGlobalConnectionString(ConnectionString)
                .WithMigrationsIn(Assembly.GetExecutingAssembly()))
            .Configure<TypeFilterOptions>(options => options.Namespace = migrationsNamespace);
        configureServices?.Invoke(services);
        Run(services, run);
    }
}
