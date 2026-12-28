// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL;

extern alias store;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;
using store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Xunit;

/// <summary>
/// Tests how the journal store is registered and which data source it takes. Creating a data source opens no
/// connection, so these tests need no database.
/// </summary>
public class PostgreSqlJournalServiceCollectionExtensionsTests
{
    private const string ConnectionString = "Host=localhost;Database=journal";

    private static readonly Dictionary<string, (Type ServiceType, object Instance)> Others = new()
    {
        [nameof(IJournalStore)] = (typeof(IJournalStore), new InMemoryJournalStore()),
        [nameof(IJournalSnapshotStore)] = (typeof(IJournalSnapshotStore), new InMemoryJournalStore()),
        [nameof(IJournalValidator)] = (typeof(IJournalValidator), new FakeJournalValidator()),
        [nameof(IJournalSnapshotValidator)] = (typeof(IJournalSnapshotValidator), new FakeJournalSnapshotValidator()),
    };

    /// <summary>
    /// Gets the services a store comes with. Another one registered first would be mixed with the PostgreSQL ones.
    /// </summary>
    /// <value>The services' names.</value>
    public static TheoryData<string> JournalServices { get; } =
    [
        nameof(IJournalStore),
        nameof(IJournalSnapshotStore),
        nameof(IJournalValidator),
        nameof(IJournalSnapshotValidator),
    ];

    /// <summary>
    /// Without a key, the store takes the unkeyed data source.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoDataSourceKeyWhenResolvingThenUsesUnkeyedDataSource()
    {
        await using var unkeyed = NpgsqlDataSource.Create(ConnectionString);
        await using var keyed = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(unkeyed)
            .AddKeyedSingleton("journal", keyed)
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();

        var store = Assert.IsType<PostgreSqlJournalStore>(provider.GetRequiredService<IJournalStore>());

        Assert.Same(unkeyed, store.DataSource);
    }

    /// <summary>
    /// With a key, the store takes the data source registered under it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenDataSourceKeyWhenResolvingThenUsesKeyedDataSource()
    {
        await using var unkeyed = NpgsqlDataSource.Create(ConnectionString);
        await using var keyed = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(unkeyed)
            .AddKeyedSingleton("journal", keyed)
            .AddCairnPostgreSqlJournal(options => options.DataSourceKey = "journal")
            .BuildServiceProvider();

        var store = Assert.IsType<PostgreSqlJournalStore>(provider.GetRequiredService<IJournalStore>());

        Assert.Same(keyed, store.DataSource);
    }

    /// <summary>
    /// The store is one instance for the container, so each table's SQL is built once.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRegisteredStoreWhenResolvingTwiceThenReturnsSameInstance()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(dataSource)
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();

        Assert.Same(provider.GetRequiredService<IJournalStore>(), provider.GetRequiredService<IJournalStore>());
    }

    /// <summary>
    /// The validator is registered with the store and checks the journal through the store's data source, so it
    /// connects as the silo's role.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRegisteredStoreWhenResolvingTheValidatorThenUsesTheStoresDataSource()
    {
        await using var unkeyed = NpgsqlDataSource.Create(ConnectionString);
        await using var keyed = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(unkeyed)
            .AddKeyedSingleton("journal", keyed)
            .AddCairnPostgreSqlJournal(options => options.DataSourceKey = "journal")
            .BuildServiceProvider();

        var validator = Assert.IsType<PostgreSqlJournalValidator>(provider.GetRequiredService<IJournalValidator>());

        Assert.Same(keyed, validator.DataSource);
        Assert.Same(validator, provider.GetRequiredService<IJournalValidator>());
        Assert.Same(validator, provider.GetRequiredService<IJournalSnapshotValidator>());
    }

    /// <summary>
    /// The journal store is also the snapshot store: one instance, on one data source, for both.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenRegisteredStoreWhenResolvingTheSnapshotStoreThenItIsTheSameInstance()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(dataSource)
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();

        var store = Assert.IsType<PostgreSqlJournalStore>(provider.GetRequiredService<IJournalStore>());

        Assert.Same(store, provider.GetRequiredService<IJournalSnapshotStore>());
    }

    /// <summary>
    /// Another store or validator registered first makes the registration throw, naming it: a silo never checks one
    /// store with another's validator, or writes to one store while the PostgreSQL validator checks another.
    /// </summary>
    /// <param name="service">The name of the service registered first.</param>
    [Theory]
    [MemberData(nameof(JournalServices))]
    public void GivenAnotherJournalServiceWhenRegisteringThenThrowsNamingIt(string service)
    {
        var (serviceType, instance) = Others[service];
        var services = new ServiceCollection().AddSingleton(serviceType, instance);

        var exception = Assert.Throws<InvalidOperationException>(() => services.AddCairnPostgreSqlJournal());

        Assert.Contains(service, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Registering twice is harmless: the second call finds only its own registrations, and adds none.
    /// </summary>
    [Fact]
    public void GivenRegisteredStoreWhenRegisteringAgainThenKeepsOneOfEach()
    {
        var services = new ServiceCollection().AddCairnPostgreSqlJournal();

        services.AddCairnPostgreSqlJournal();

        Assert.All(
            Others,
            others => Assert.Single(services, descriptor => descriptor.ServiceType == others.Value.ServiceType));
    }

    /// <summary>
    /// A keyed store is never resolved as the journal store, so it doesn't stop the registration.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenKeyedStoreWhenRegisteringThenRegistersThePostgreSqlStore()
    {
        await using var dataSource = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(dataSource)
            .AddKeyedSingleton<IJournalStore>("other", new InMemoryJournalStore())
            .AddCairnPostgreSqlJournal()
            .BuildServiceProvider();

        Assert.IsType<PostgreSqlJournalStore>(provider.GetRequiredService<IJournalStore>());
    }

    /// <summary>
    /// The options are validated: a blank key fails when the options are read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBlankDataSourceKeyWhenReadingOptionsThenThrowsOptionsValidationException()
    {
        await using var provider = new ServiceCollection()
            .AddCairnPostgreSqlJournal(options => options.DataSourceKey = " ")
            .BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<PostgreSqlJournalOptions>>().Value);
    }

    /// <summary>
    /// The options are validated when the host starts, not only on first use.
    /// </summary>
    [Fact]
    public void GivenRegisteredStoreWhenListingServicesThenValidatesOnStart()
    {
        var services = new ServiceCollection().AddCairnPostgreSqlJournal();

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IStartupValidator));
    }

    /// <summary>
    /// The eraser takes the data source under its own key, apart from the store's.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEraserDataSourceKeyWhenResolvingThenEraserAndStoreUseTheirOwnDataSources()
    {
        await using var silo = NpgsqlDataSource.Create(ConnectionString);
        await using var eraser = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(silo)
            .AddKeyedSingleton("journal_eraser", eraser)
            .AddCairnPostgreSqlJournal()
            .AddCairnPostgreSqlJournalEraser(options => options.DataSourceKey = "journal_eraser")
            .BuildServiceProvider();

        var resolved = Assert.IsType<PostgreSqlJournalEraser>(provider.GetRequiredService<IJournalEraser>());
        var store = Assert.IsType<PostgreSqlJournalStore>(provider.GetRequiredService<IJournalStore>());

        Assert.Same(eraser, resolved.DataSource);
        Assert.Same(silo, store.DataSource);
    }

    /// <summary>
    /// Without a key, the eraser takes the unkeyed data source.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoEraserDataSourceKeyWhenResolvingThenUsesUnkeyedDataSource()
    {
        await using var unkeyed = NpgsqlDataSource.Create(ConnectionString);
        await using var provider = new ServiceCollection()
            .AddSingleton(unkeyed)
            .AddCairnPostgreSqlJournalEraser()
            .BuildServiceProvider();

        var resolved = Assert.IsType<PostgreSqlJournalEraser>(provider.GetRequiredService<IJournalEraser>());

        Assert.Same(unkeyed, resolved.DataSource);
    }

    /// <summary>
    /// The eraser's options are validated: a blank key fails when the options are read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenBlankEraserDataSourceKeyWhenReadingOptionsThenThrowsOptionsValidationException()
    {
        await using var provider = new ServiceCollection()
            .AddCairnPostgreSqlJournalEraser(options => options.DataSourceKey = string.Empty)
            .BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<PostgreSqlJournalEraserOptions>>().Value);
    }

    /// <summary>
    /// The eraser's options are validated when the host starts.
    /// </summary>
    [Fact]
    public void GivenRegisteredEraserWhenListingServicesThenValidatesOnStart()
    {
        var services = new ServiceCollection().AddCairnPostgreSqlJournalEraser();

        Assert.Contains(services, descriptor => descriptor.ServiceType == typeof(IStartupValidator));
    }
}
