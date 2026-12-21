// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;

using FluentMigrator.Runner.Initialization;

/// <summary>
/// Lists Cairn's migrations for a FluentMigrator runner. FluentMigrator's assembly scan only sees public types; Cairn's
/// migrations are internal, so they aren't API surface.
/// </summary>
internal sealed class JournalMigrationSourceItem : IMigrationSourceItem
{
    /// <inheritdoc />
    public IEnumerable<Type> MigrationTypeCandidates { get; } =
        typeof(JournalMigrationSourceItem).Assembly
            .GetTypes()
            .Where(type => type.Namespace == typeof(JournalMigrationSourceItem).Namespace)
            .ToArray();
}
