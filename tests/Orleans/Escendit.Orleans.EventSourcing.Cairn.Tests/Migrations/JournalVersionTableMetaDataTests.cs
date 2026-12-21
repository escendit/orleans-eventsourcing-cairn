// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Migrations;

using Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests the description of Cairn's own version table, kept apart from an application's.
/// </summary>
public class JournalVersionTableMetaDataTests
{
    /// <summary>
    /// The schema and table come from the options, and every other name is derived from them.
    /// </summary>
    [Fact]
    public void GivenOptionsWhenDescribingTheVersionTableThenUsesTheirNames()
    {
        var options = Options.Create(new JournalMigrationOptions
        {
            VersionTableSchemaName = "cairn",
            VersionTableName = "version_info",
        });

        var metaData = new JournalVersionTableMetaData(options);

        Assert.Equal("cairn", metaData.SchemaName);
        Assert.Equal("version_info", metaData.TableName);
        Assert.Equal("version", metaData.ColumnName);
        Assert.Equal("applied_on", metaData.AppliedOnColumnName);
        Assert.Equal("description", metaData.DescriptionColumnName);
        Assert.Equal("version_info_version_key", metaData.UniqueIndexName);
        Assert.False(metaData.OwnsSchema);
        Assert.False(metaData.CreateWithPrimaryKey);
    }

    /// <summary>
    /// With the defaults, the version table is <c>public.cairn_version_info</c>, not FluentMigrator's
    /// <c>VersionInfo</c>, so an application's own migrations keep their history apart.
    /// </summary>
    [Fact]
    public void GivenDefaultOptionsWhenDescribingTheVersionTableThenIsCairnVersionInfo()
    {
        var metaData = new JournalVersionTableMetaData(Options.Create(new JournalMigrationOptions()));

        Assert.Equal("public", metaData.SchemaName);
        Assert.Equal("cairn_version_info", metaData.TableName);
        Assert.Equal("cairn_version_info_version_key", metaData.UniqueIndexName);
    }
}
