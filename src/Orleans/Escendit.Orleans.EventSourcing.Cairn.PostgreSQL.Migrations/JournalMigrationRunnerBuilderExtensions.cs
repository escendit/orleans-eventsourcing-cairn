// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;
using FluentMigrator.Runner;
using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

/// <summary>
/// Adds Cairn's own migrations to a FluentMigrator runner.
/// </summary>
public static class JournalMigrationRunnerBuilderExtensions
{
    /// <summary>
    /// Adds Cairn's migrations, which create the <c>journals</c> schema, the catalog, the shared sequence, and the
    /// <c>relays</c> schema, and later change the shape of every journal table, with Cairn's own version table.
    /// </summary>
    /// <remarks>
    /// Use a runner of its own for Cairn's migrations, and run it before the application's runner, whose
    /// migrations call <c>Create.JournalTable</c>. A FluentMigrator runner keeps one version table, so the two
    /// histories stay apart. The runner can't use <see cref="RunnerOptions.TransactionPerSession"/>, which would run
    /// every one of Cairn's migrations in the session's transaction: resolving the runner fails with it.
    /// </remarks>
    /// <param name="builder">The runner builder.</param>
    /// <param name="configure">Configures the options, such as the version table's name, or <see langword="null"/>
    /// for the defaults.</param>
    /// <returns>The same runner builder, for chaining.</returns>
    public static IMigrationRunnerBuilder AddCairnJournal(
        this IMigrationRunnerBuilder builder,
        Action<JournalMigrationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = builder.Services.AddOptions<JournalMigrationOptions>();
        if (configure is not null)
        {
            options.Configure(configure);
        }

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<JournalMigrationOptions>, JournalMigrationOptionsValidator>());
        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<RunnerOptions>, JournalRunnerOptionsValidator>());
        builder.Services.AddScoped<IVersionTableMetaDataAccessor>(services =>
            new PassThroughVersionTableMetaDataAccessor(
                new JournalVersionTableMetaData(services.GetRequiredService<IOptions<JournalMigrationOptions>>())));

        builder.Services.AddSingleton<IMigrationSourceItem, JournalMigrationSourceItem>();

        return builder;
    }
}
