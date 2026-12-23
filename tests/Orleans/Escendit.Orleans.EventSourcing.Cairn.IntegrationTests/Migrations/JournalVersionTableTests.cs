// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Migrations;

using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests that Cairn's version table can be named at setup, through the options.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class JournalVersionTableTests(PostgreSqlContainerFixture postgres)
{
    /// <summary>
    /// A schema and table name set in the options are used for Cairn's version table.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenCustomVersionTableWhenMigratingUpThenRecordsTheVersionThere()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "version_table_custom", cancellationToken);
        await database.ScalarAsync<object>("CREATE SCHEMA cairn", cancellationToken);

        database.MigrateCairnUp(options =>
        {
            options.VersionTableSchemaName = "cairn";
            options.VersionTableName = "version_info";
        });

        Assert.True(await database.ExistsAsync(
            "SELECT 1 FROM cairn.version_info WHERE version = 20261221120000",
            cancellationToken));
        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.tables WHERE table_name = 'cairn_version_info'",
            cancellationToken));
    }

    /// <summary>
    /// An invalid name in the options stops the run before anything changes.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenInvalidVersionTableNameWhenMigratingUpThenThrowsAndChangesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await JournalDatabase.CreateAsync(postgres, "version_table_invalid", cancellationToken);

        Assert.Throws<OptionsValidationException>(
            () => database.MigrateCairnUp(options => options.VersionTableName = "Version Info"));

        Assert.False(await database.ExistsAsync(
            "SELECT 1 FROM information_schema.schemata WHERE schema_name = 'journals'",
            cancellationToken));
    }
}
