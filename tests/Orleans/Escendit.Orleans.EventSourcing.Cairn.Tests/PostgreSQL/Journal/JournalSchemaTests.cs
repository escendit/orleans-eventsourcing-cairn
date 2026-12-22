// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.PostgreSQL.Journal;

extern alias store;

using System.Reflection;
using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations.Versions;
using FluentMigrator;
using Xunit;
using StoreJournalSchema = store::Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Journal.JournalSchema;

/// <summary>
/// Tests the names and the version the journal store expects of the schema Cairn's migrations create.
/// </summary>
public class JournalSchemaTests
{
    /// <summary>
    /// The schema version the journal store needs is the version of Cairn's latest migration, so a migration that
    /// changes the shape can't be added without the store asking for it.
    /// </summary>
    [Fact]
    public void GivenCairnsMigrationsWhenReadingTheRequiredVersionThenItIsTheLatestMigration()
    {
        var latest = new JournalMigrationSourceItem().MigrationTypeCandidates
            .Select(type => type.GetCustomAttribute<MigrationAttribute>())
            .OfType<MigrationAttribute>()
            .Max(migration => migration.Version);

        Assert.Equal(StoreJournalSchema.RequiredVersion, latest);
    }
}
