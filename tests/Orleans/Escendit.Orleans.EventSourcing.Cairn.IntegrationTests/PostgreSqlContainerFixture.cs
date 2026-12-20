// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

[assembly: Xunit.AssemblyFixture(typeof(Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.PostgreSqlContainerFixture))]

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests;

using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

/// <summary>
/// Runs one PostgreSQL server in Docker for every test of the assembly.
/// </summary>
public sealed class PostgreSqlContainerFixture : IAsyncLifetime
{
    /// <summary>
    /// The PostgreSQL server image, pinned by the digest of its multi-platform image index.
    /// </summary>
    internal const string Image =
        "docker.io/library/postgres:18.7-alpine@sha256:8b91ad9fee480dd9c050dd82285299bd6922db2a7cf19afb00fdb936ec561ce5";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    /// <summary>
    /// Gets the connection string of the PostgreSQL server.
    /// </summary>
    /// <value>The connection string.</value>
    public string ConnectionString => _container.GetConnectionString();

    /// <summary>
    /// Creates a data source for the PostgreSQL server. The caller disposes it.
    /// </summary>
    /// <returns>The data source.</returns>
    public NpgsqlDataSource CreateDataSource() => NpgsqlDataSource.Create(ConnectionString);

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => await _container.StartAsync(TestContext.Current.CancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
