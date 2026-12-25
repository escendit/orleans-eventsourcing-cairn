// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay;

using System.Globalization;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Relay.Contract;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Relay;
using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using RelayAll = Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Journal.Applications.RelayAll.M20261221130100GrantRelayAccess;

/// <summary>
/// A journal for the relay's tests: a database of its own with Cairn's migrations and the journal tables of
/// <c>sales.order</c> and <c>sales.invoice</c>, granted to the relay's role with <c>Create.RelayAccess</c>. Events are
/// appended through the journal store, and read through the relay's public registration, as the relay's role.
/// </summary>
public sealed class RelayJournal : IRelayContractJournal
{
    /// <summary>
    /// How long a claim waits after a read that found nothing, the first time.
    /// </summary>
    public static readonly TimeSpan PollDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How often a claim checks its lock.
    /// </summary>
    public static readonly TimeSpan LockCheckInterval = TimeSpan.FromSeconds(10);

    // An event of sales.order, inserted the way the journal store inserts it, in a transaction a test controls: $1 the
    // aggregate id, $2 the version, $3 the id.
    private const string InsertSalesOrder =
        """
        INSERT INTO journals.sales_order
            (organization, aggregate_id, version, id, source, type, datacontenttype, data,
                authtype, authid, occurred_at, raised_at)
        SELECT 'org-01', $1, $2, $3, '/sales/order', 'com.example.sales.order.placed.v1', 'application/json',
            '{"total": 10}', 'service', 'sales', '2027-01-15T09:30:00Z', '2027-01-15T09:30:00Z'
        WHERE $2 = 1 OR EXISTS (
            SELECT 1 FROM journals.sales_order WHERE organization = 'org-01' AND aggregate_id = $1 AND version = $2 - 1)
        """;

    private readonly List<ServiceProvider> _providers = [];
    private JournalDatabase? _database;
    private NpgsqlDataSource? _relayDataSource;
    private ServiceProvider? _store;

    private RelayJournal()
    {
    }

    /// <summary>
    /// Gets the test's database.
    /// </summary>
    /// <value>The database.</value>
    public JournalDatabase Database => _database ?? throw new InvalidOperationException("The journal isn't created.");

    /// <summary>
    /// Gets a data source that connects as the relay's role.
    /// </summary>
    /// <value>The data source.</value>
    public NpgsqlDataSource RelayDataSource =>
        _relayDataSource ?? throw new InvalidOperationException("The journal isn't created.");

    /// <summary>
    /// Gets the journal store events are appended with.
    /// </summary>
    /// <value>The store.</value>
    public IJournalStore Store =>
        _store?.GetRequiredService<IJournalStore>() ?? throw new InvalidOperationException("The journal isn't created.");

    /// <summary>
    /// Gets the clock every strategy created here waits on.
    /// </summary>
    /// <value>The clock.</value>
    public ManualTimeProvider Time { get; } = new(new DateTimeOffset(2027, 1, 15, 9, 30, 0, TimeSpan.Zero));

    /// <inheritdoc />
    TimeSpan IRelayContractJournal.PollDelay => PollDelay;

    /// <summary>
    /// Creates the journal for one test.
    /// </summary>
    /// <param name="postgres">The PostgreSQL server.</param>
    /// <param name="name">The database name, unique to the test.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The journal.</returns>
    public static async Task<RelayJournal> CreateAsync(
        PostgreSqlContainerFixture postgres,
        string name,
        CancellationToken cancellationToken)
    {
        var journal = new RelayJournal();
        try
        {
            await journal.InitializeAsync(postgres, name, cancellationToken);
            return journal;
        }
        catch
        {
            await journal.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Creates a data source that connects as the relay's role, set once per physical connection.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <returns>The data source.</returns>
    public static NpgsqlDataSource CreateRelayRoleDataSource(JournalDatabase database) =>
        CreateRoleDataSource(database, RelayAll.Role);

    /// <summary>
    /// Creates a data source that connects as a role, set once per physical connection.
    /// </summary>
    /// <param name="database">The database.</param>
    /// <param name="role">The role.</param>
    /// <returns>The data source.</returns>
    public static NpgsqlDataSource CreateRoleDataSource(JournalDatabase database, string role)
    {
        ArgumentNullException.ThrowIfNull(database);

        // SET ROLE, with the role as a parameter.
        const string SetRole = "SELECT set_config('role', $1, false)";

        // A pooled connection keeps its role: by default, Npgsql resets the session (DISCARD ALL) when a connection
        // goes back to the pool, which resets the role too.
        var builder = new NpgsqlDataSourceBuilder(database.ConnectionString);
        builder.ConnectionStringBuilder.NoResetOnClose = true;
        return builder
            .UsePhysicalConnectionInitializer(
                connection =>
                {
                    using var command = new NpgsqlCommand(SetRole, connection);
                    command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = role });
                    command.ExecuteNonQuery();
                },
                async connection =>
                {
                    await using var command = new NpgsqlCommand(SetRole, connection);
                    command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = role });
                    await command.ExecuteNonQueryAsync();
                })
            .Build();
    }

    /// <summary>
    /// Returns an event with fixed, neutral values, numbered so a test can tell them apart.
    /// </summary>
    /// <param name="number">The event's number, in its id.</param>
    /// <returns>The event.</returns>
    public static JournalEvent CreateEvent(int number) => JournalStoreDatabase.CreateEvent(number);

    /// <summary>
    /// Returns the id <see cref="CreateEvent"/> gives an event.
    /// </summary>
    /// <param name="number">The event's number.</param>
    /// <returns>The id.</returns>
    public static Guid EventId(int number) => CreateEvent(number).Id;

    /// <summary>
    /// Inserts an event of <c>sales.order</c>, with the store's guard, in an open transaction.
    /// </summary>
    /// <param name="pending">The open transaction.</param>
    /// <param name="aggregateId">The aggregate id, in <c>org-01</c>.</param>
    /// <param name="version">The event's version.</param>
    /// <param name="number">The event's number, in its id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the row is inserted.</returns>
    public static async Task InsertAsync(
        PendingAppend pending,
        string aggregateId,
        int version,
        int number,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        await pending.ExecuteAsync(InsertSalesOrder, cancellationToken, aggregateId, version, EventId(number));
    }

    /// <inheritdoc />
    public IJournalRelayStrategy CreateStrategy(string relay) => CreateStrategy(relay, configure: null);

    /// <summary>
    /// Creates a strategy as one relay instance would, through <c>AddCairnRelay</c> and <c>UsePostgreSql</c>, on the
    /// relay's role and this journal's clock.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="configure">Configures the transaction horizon, or <see langword="null"/> for this journal's.</param>
    /// <returns>The strategy.</returns>
    public IJournalRelayStrategy CreateStrategy(string relay, Action<TransactionHorizonOptions>? configure) =>
        CreateStrategy(relay, RelayDataSource, configure);

    /// <summary>
    /// Creates a strategy as <see cref="CreateStrategy(string, Action{TransactionHorizonOptions}?)"/> does, on a data
    /// source of the test's, such as one that connects as another role.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="dataSource">The relay's data source.</param>
    /// <param name="configure">Configures the transaction horizon, or <see langword="null"/> for this journal's.</param>
    /// <returns>The strategy.</returns>
    public IJournalRelayStrategy CreateStrategy(
        string relay,
        NpgsqlDataSource dataSource,
        Action<TransactionHorizonOptions>? configure) =>
        CreateRelayServices(relay, dataSource, configure).GetRequiredKeyedService<IJournalRelayStrategy>(relay);

    /// <summary>
    /// Creates the services of one relay instance, as <see cref="CreateStrategy(string, NpgsqlDataSource, Action{TransactionHorizonOptions}?)"/>
    /// does, for a test that needs more of them than the strategy, such as its meters.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="dataSource">The relay's data source.</param>
    /// <param name="configure">Configures the transaction horizon, or <see langword="null"/> for this journal's.</param>
    /// <returns>The services. They live as long as the journal.</returns>
    public IServiceProvider CreateRelayServices(
        string relay,
        NpgsqlDataSource dataSource,
        Action<TransactionHorizonOptions>? configure)
    {
        var provider = new ServiceCollection()
            .AddSingleton<TimeProvider>(Time)
            .AddKeyedSingleton("relay-db", dataSource)
            .AddCairnRelay(relay, builder => builder
                .WithPublisher(_ => new RecordingPublisher())
                .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon(options =>
                {
                    options.PollMinDelay = PollDelay;
                    options.PollMaxDelay = PollDelay;
                    options.LockCheckInterval = LockCheckInterval;
                    options.BatchSize = 2;
                    configure?.Invoke(options);
                })))
            .BuildServiceProvider();
        _providers.Add(provider);
        return provider;
    }

    /// <summary>
    /// Appends one event through the journal store.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="aggregateId">The aggregate id, in <c>org-01</c>.</param>
    /// <param name="version">The event's version.</param>
    /// <param name="number">The event's number.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the event is committed.</returns>
    public async Task AppendAsync(
        string aggregateType,
        string aggregateId,
        int version,
        int number,
        CancellationToken cancellationToken)
    {
        var appended = await Store.AppendAsync(
            new JournalStreamId(aggregateType, "org-01", aggregateId),
            version - 1,
            [CreateEvent(number)],
            cancellationToken);
        if (!appended)
        {
            throw new InvalidOperationException($"{aggregateType}/{aggregateId} isn't at version {version - 1}.");
        }
    }

    /// <inheritdoc />
    async Task<IPendingAppend> IRelayContractJournal.BeginAppendAsync(
        string aggregateId,
        int version,
        int number,
        CancellationToken cancellationToken) =>
        await BeginAppendAsync(aggregateId, version, number, cancellationToken);

    /// <inheritdoc />
    public async Task<int> NextVersionAsync(string aggregateId, CancellationToken cancellationToken) =>
        await Database.ScalarAsync<int>(
            "SELECT coalesce(max(version), 0) + 1 FROM journals.sales_order WHERE organization = 'org-01' AND aggregate_id = $1",
            cancellationToken,
            aggregateId);

    /// <inheritdoc />
    public int NumberOf(RelayedEvent relayedEvent)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        return int.Parse(relayedEvent.Id.ToString()[^12..], CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    /// <remarks>Ends the connection of every claim on this database, and waits until each has ended.</remarks>
    public Task LoseClaimsAsync(CancellationToken cancellationToken) =>
        Database.ScalarAsync<object>(
            """
            SELECT count(pg_terminate_backend(pid, 10000)) FROM pg_catalog.pg_locks
            WHERE locktype = 'advisory' AND classid = 1128352082 AND database = (
                SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database())
            """,
            cancellationToken);

    /// <inheritdoc />
    /// <remarks>Lets the claims' next lock check fall due.</remarks>
    public async Task LetClaimsNoticeAsync(CancellationToken cancellationToken)
    {
        await WaitForTimerAsync(LockCheckInterval, cancellationToken);
        Time.Advance(LockCheckInterval);
    }

    /// <summary>
    /// Inserts an event of <c>sales.order</c>, with the store's guard, in a transaction that stays open.
    /// </summary>
    /// <param name="aggregateId">The aggregate id, in <c>org-01</c>.</param>
    /// <param name="version">The event's version.</param>
    /// <param name="number">The event's number, in its id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The open transaction.</returns>
    public async Task<PendingAppend> BeginAppendAsync(
        string aggregateId,
        int version,
        int number,
        CancellationToken cancellationToken)
    {
        var pending = await PendingAppend.BeginAsync(Database.DataSource, cancellationToken);
        await InsertAsync(pending, aggregateId, version, number, cancellationToken);
        return pending;
    }

    /// <summary>
    /// Waits until a timer of a length is armed on the clock, skipping the others.
    /// </summary>
    /// <param name="dueTime">The timer's length.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once one is armed.</returns>
    public async Task WaitForTimerAsync(TimeSpan dueTime, CancellationToken cancellationToken)
    {
        while (await Time.NextTimerAsync(cancellationToken) != dueTime)
        {
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var provider in _providers)
        {
            await provider.DisposeAsync();
        }

        if (_store is not null)
        {
            await _store.DisposeAsync();
        }

        if (_relayDataSource is not null)
        {
            await _relayDataSource.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    // A database with Cairn's migrations and the journal tables, granted to the relay's role.
    private async Task InitializeAsync(PostgreSqlContainerFixture postgres, string name, CancellationToken cancellationToken)
    {
        _database = await JournalDatabase.CreateAsync(postgres, name, cancellationToken);
        await _database.EnsureRoleAsync(RelayAll.Role, cancellationToken);
        _database.MigrateCairnUp();
        _database.MigrateApplicationUp(typeof(RelayAll).Namespace!);
        _relayDataSource = CreateRelayRoleDataSource(_database);
        _store = JournalStoreDatabase.CreateServices(_database.DataSource);
    }

    private sealed class RecordingPublisher : IJournalEventPublisher
    {
        public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
