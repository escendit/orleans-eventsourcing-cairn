// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests;

using global::Orleans.TestingHost;
using Xunit;

/// <summary>
/// Checks that the integration test environment works: PostgreSQL in Testcontainers and an Orleans test cluster.
/// </summary>
/// <param name="postgres">The PostgreSQL server.</param>
public class SmokeTests(PostgreSqlContainerFixture postgres)
{
    /// <summary>
    /// The PostgreSQL server accepts connections and runs the pinned major version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Given_PostgreSqlContainer_When_QueryingTheServerVersion_Then_ReturnsThePinnedMajor()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var dataSource = postgres.CreateDataSource();
        await using var command = dataSource.CreateCommand("SHOW server_version_num");

        var version = (string?)await command.ExecuteScalarAsync(cancellationToken);

        Assert.NotNull(version);
        Assert.StartsWith("18", version, StringComparison.Ordinal);
    }

    /// <summary>
    /// An Orleans test cluster with the custom storage log-consistency provider deploys.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task Given_CustomStorageProvider_When_DeployingATestCluster_Then_OneSiloStarts()
    {
        var builder = new InProcessTestClusterBuilder(1);
        builder.ConfigureSilo((_, silo) => silo.AddCustomStorageBasedLogConsistencyProviderAsDefault());
        await using var cluster = builder.Build();

        await cluster.DeployAsync(TestContext.Current.CancellationToken);

        Assert.Single(cluster.Silos);
    }
}
