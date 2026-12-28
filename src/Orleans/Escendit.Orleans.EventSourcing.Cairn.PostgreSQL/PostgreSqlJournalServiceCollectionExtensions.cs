// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

/// <summary>
/// Registers the PostgreSQL journal store.
/// </summary>
public static class PostgreSqlJournalServiceCollectionExtensions
{
    // The factories are fields, so each registration carries the same delegate every time: that's how a later call
    // tells its own registrations from another store's or validator, which it must never be mixed with.
    private static readonly Func<IServiceProvider, object> Store =
        provider => provider.GetRequiredService<PostgreSqlJournalStore>();

    private static readonly Func<IServiceProvider, object> Validator =
        provider => provider.GetRequiredService<PostgreSqlJournalValidator>();

    private static readonly (Type ServiceType, Func<IServiceProvider, object> Factory)[] JournalServices =
    [
        (typeof(IJournalStore), Store),
        (typeof(IJournalSnapshotStore), Store),
        (typeof(IJournalValidator), Validator),
        (typeof(IJournalSnapshotValidator), Validator),
    ];

    /// <summary>
    /// Registers the PostgreSQL journal store as the <see cref="IJournalStore"/> and the
    /// <see cref="IJournalSnapshotStore"/>, one singleton for both, and its checks as the
    /// <see cref="IJournalValidator"/> and the <see cref="IJournalSnapshotValidator"/>, one singleton for both.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The store takes the <see cref="NpgsqlDataSource"/> registered under
    /// <see cref="PostgreSqlJournalOptions.DataSourceKey"/>, or the unkeyed one. Register it yourself, with the
    /// connection string and credentials of the role the silo runs as. That role needs <c>SELECT</c> and
    /// <c>INSERT</c> on the journal tables, and <c>SELECT</c>, <c>INSERT</c>, and <c>UPDATE</c> on the snapshot
    /// tables, which <c>Create.JournalTable</c> grants, and nothing more.
    /// </para>
    /// <para>
    /// The validator connects through the same data source, so it checks the rights of the same role. It only reads:
    /// the schema version, the catalog, and each journal table's and snapshot table's rights and columns.
    /// </para>
    /// <para>
    /// A store comes with its validators, so the silo never checks one store with another's validator. Registering
    /// another <see cref="IJournalStore"/>, <see cref="IJournalSnapshotStore"/>, <see cref="IJournalValidator"/>, or
    /// <see cref="IJournalSnapshotValidator"/> first is an error. Calling this method again is harmless.
    /// </para>
    /// <para>
    /// The options are validated when the host starts.
    /// </para>
    /// </remarks>
    /// <param name="services">The services.</param>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The same services, for chaining.</returns>
    /// <exception cref="InvalidOperationException">
    /// Another journal store or validator is already registered, unkeyed, for one of those services.
    /// </exception>
    public static IServiceCollection AddCairnPostgreSqlJournal(
        this IServiceCollection services,
        Action<PostgreSqlJournalOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ThrowIfAnotherJournalIsRegistered(services);

        var options = services.AddOptions<PostgreSqlJournalOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options.ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PostgreSqlJournalOptions>, PostgreSqlJournalOptionsValidator>());

        // One store for both interfaces: snapshots are read and written on the journal's own data source, so a
        // snapshot is only ever checked against the events it was taken from.
        services.TryAddSingleton(provider => new PostgreSqlJournalStore(GetDataSource(
            provider,
            provider.GetRequiredService<IOptions<PostgreSqlJournalOptions>>().Value.DataSourceKey)));
        services.TryAddSingleton(provider => new PostgreSqlJournalValidator(GetDataSource(
            provider,
            provider.GetRequiredService<IOptions<PostgreSqlJournalOptions>>().Value.DataSourceKey)));
        foreach (var (serviceType, factory) in JournalServices)
        {
            services.TryAdd(ServiceDescriptor.Singleton(serviceType, factory));
        }

        return services;
    }

    /// <summary>
    /// Registers the PostgreSQL journal eraser as the <see cref="IJournalEraser"/>, a singleton.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The eraser takes the <see cref="NpgsqlDataSource"/> registered under
    /// <see cref="PostgreSqlJournalEraserOptions.DataSourceKey"/>, or the unkeyed one. It deletes, so its role
    /// needs <c>DELETE</c> (and <c>SELECT</c>) on every journal table, <c>SELECT</c> on <c>journals.aggregates</c>,
    /// and <c>USAGE</c> on the <c>journals</c> schema. <c>Create.JournalTable</c> doesn't grant <c>DELETE</c>, and the
    /// silo's role shouldn't have it: use a data source of its own, keyed, for the eraser.
    /// </para>
    /// <para>
    /// The options are validated when the host starts.
    /// </para>
    /// </remarks>
    /// <param name="services">The services.</param>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The same services, for chaining.</returns>
    public static IServiceCollection AddCairnPostgreSqlJournalEraser(
        this IServiceCollection services,
        Action<PostgreSqlJournalEraserOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = services.AddOptions<PostgreSqlJournalEraserOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        options.ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PostgreSqlJournalEraserOptions>, PostgreSqlJournalOptionsValidator>());
        services.TryAddSingleton<IJournalEraser>(provider => new PostgreSqlJournalEraser(GetDataSource(
            provider,
            provider.GetRequiredService<IOptions<PostgreSqlJournalEraserOptions>>().Value.DataSourceKey)));

        return services;
    }

    // A keyed registration is never resolved as the journal's, so only the unkeyed ones count.
    private static void ThrowIfAnotherJournalIsRegistered(IServiceCollection services)
    {
        List<string> others =
        [
            .. JournalServices
                .Where(journalService => services.Any(descriptor =>
                    !descriptor.IsKeyedService
                    && descriptor.ServiceType == journalService.ServiceType
                    && !ReferenceEquals(descriptor.ImplementationFactory, journalService.Factory)))
                .Select(journalService => journalService.ServiceType.Name),
        ];
        if (others.Count > 0)
        {
            throw new InvalidOperationException(
                $"AddCairnPostgreSqlJournal() can't register the PostgreSQL journal: {string.Join(", ", others)} "
                + $"{(others.Count == 1 ? "is" : "are")} already registered by something else. A store comes with its "
                + "own validators, so a silo never checks one store with another's validator. Remove the other "
                + "registration, or register your own store and its validators without AddCairnPostgreSqlJournal().");
        }
    }

    private static NpgsqlDataSource GetDataSource(IServiceProvider provider, string? key) =>
        key is null
            ? provider.GetRequiredService<NpgsqlDataSource>()
            : provider.GetRequiredKeyedService<NpgsqlDataSource>(key);
}
