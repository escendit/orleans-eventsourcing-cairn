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
    /// The options are validated when the host starts.
    /// </para>
    /// </remarks>
    /// <param name="services">The services.</param>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The same services, for chaining.</returns>
    public static IServiceCollection AddCairnPostgreSqlJournal(
        this IServiceCollection services,
        Action<PostgreSqlJournalOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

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
        services.TryAddSingleton<IJournalStore>(provider => provider.GetRequiredService<PostgreSqlJournalStore>());
        services.TryAddSingleton<IJournalSnapshotStore>(
            provider => provider.GetRequiredService<PostgreSqlJournalStore>());
        services.TryAddSingleton(provider => new PostgreSqlJournalValidator(GetDataSource(
            provider,
            provider.GetRequiredService<IOptions<PostgreSqlJournalOptions>>().Value.DataSourceKey)));
        services.TryAddSingleton<IJournalValidator>(
            provider => provider.GetRequiredService<PostgreSqlJournalValidator>());
        services.TryAddSingleton<IJournalSnapshotValidator>(
            provider => provider.GetRequiredService<PostgreSqlJournalValidator>());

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

    private static NpgsqlDataSource GetDataSource(IServiceProvider provider, string? key) =>
        key is null
            ? provider.GetRequiredService<NpgsqlDataSource>()
            : provider.GetRequiredKeyedService<NpgsqlDataSource>(key);
}
