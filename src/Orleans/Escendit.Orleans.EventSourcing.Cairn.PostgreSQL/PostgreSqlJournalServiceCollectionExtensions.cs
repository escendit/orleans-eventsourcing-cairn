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
    /// Registers the PostgreSQL journal store as the <see cref="IJournalStore"/>, a singleton.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The store takes the <see cref="NpgsqlDataSource"/> registered under
    /// <see cref="PostgreSqlJournalOptions.DataSourceKey"/>, or the unkeyed one. Register it yourself, with the
    /// connection string and credentials of the role the silo runs as. That role needs <c>SELECT</c> and
    /// <c>INSERT</c> on the journal tables, which <c>Create.JournalTable</c> grants, and nothing more.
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
        services.TryAddSingleton<IJournalStore>(provider => new PostgreSqlJournalStore(GetDataSource(
            provider,
            provider.GetRequiredService<IOptions<PostgreSqlJournalOptions>>().Value.DataSourceKey)));

        return services;
    }

    private static NpgsqlDataSource GetDataSource(IServiceProvider provider, string? key) =>
        key is null
            ? provider.GetRequiredService<NpgsqlDataSource>()
            : provider.GetRequiredKeyedService<NpgsqlDataSource>(key);
}
