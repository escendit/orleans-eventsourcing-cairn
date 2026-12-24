// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;

using FluentMigrator.Runner.Initialization;
using Microsoft.Extensions.Options;

/// <summary>
/// Validates the <see cref="RunnerOptions"/> of Cairn's runner: it can't use one transaction for the whole session.
/// </summary>
/// <remarks>
/// Cairn's migration that builds the relay's index on every journal table runs outside a transaction, since
/// PostgreSQL doesn't allow <c>CREATE INDEX CONCURRENTLY</c> in one. Under <see cref="RunnerOptions.TransactionPerSession"/>,
/// FluentMigrator runs such a migration inside the session's transaction, where it would fail. Cairn's runner is its own
/// (see <see cref="JournalMigrationRunnerBuilderExtensions.AddCairnJournal"/>), so this doesn't touch the application's.
/// </remarks>
internal sealed class JournalRunnerOptionsValidator : IValidateOptions<RunnerOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, RunnerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.TransactionPerSession
            ? ValidateOptionsResult.Fail(
                $"Cairn's runner can't use {nameof(RunnerOptions.TransactionPerSession)}: one of Cairn's migrations "
                + "builds an index on every journal table concurrently, which PostgreSQL only allows outside a "
                + "transaction. Run Cairn's migrations in a runner of their own, with one transaction per migration, "
                + "FluentMigrator's default. Nothing was migrated.")
            : ValidateOptionsResult.Success;
    }
}
