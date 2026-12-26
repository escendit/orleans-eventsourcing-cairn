// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates the <see cref="RunnerOptions"/> of Cairn's runner: it can't use one transaction for the whole session.
/// </summary>
/// <remarks>
/// Cairn's migrations are written to run each in a transaction of its own, FluentMigrator's default, or outside a
/// transaction where PostgreSQL requires it, as to build an index concurrently. Under
/// <see cref="RunnerOptions.TransactionPerSession"/>, FluentMigrator runs every migration inside the session's
/// transaction, so it keeps that choice from them. Cairn's runner is its own (see
/// <see cref="JournalMigrationRunnerBuilderExtensions.AddCairnJournal"/>), so this doesn't touch the application's.
/// </remarks>
internal sealed class JournalRunnerOptionsValidator : IValidateOptions<RunnerOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, RunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.TransactionPerSession
            ? ValidateOptionsResult.Fail(
                $"Cairn's runner can't use {nameof(RunnerOptions.TransactionPerSession)}: Cairn's migrations each run "
                + "in a transaction of their own, or outside a transaction where PostgreSQL requires it. Run Cairn's "
                + "migrations in a runner of their own, with one transaction per migration, FluentMigrator's default. "
                + "Nothing was migrated.")
            : ValidateOptionsResult.Success;
    }
}
