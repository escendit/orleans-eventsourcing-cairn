// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using Testcontainers.PostgreSql;

/// <summary>
/// A PostgreSQL server in Docker for one benchmark process.
/// </summary>
public sealed class PostgreSqlServer : IAsyncDisposable
{
    /// <summary>
    /// The PostgreSQL server image: the one the integration tests pin (<c>PostgreSqlContainerFixture.Image</c>), by the
    /// digest of its multi-platform image index. Change both together.
    /// </summary>
    public const string Image =
        "docker.io/library/postgres:18.7-alpine@sha256:8b91ad9fee480dd9c050dd82285299bd6922db2a7cf19afb00fdb936ec561ce5";

    private readonly PostgreSqlContainer _container;

    private PostgreSqlServer(PostgreSqlContainer container)
    {
        _container = container;
    }

    /// <summary>
    /// Gets the connection string of the server, as its superuser.
    /// </summary>
    /// <value>The connection string.</value>
    public string ConnectionString => _container.GetConnectionString();

    /// <summary>
    /// Starts a server.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The server, started.</returns>
    public static async Task<PostgreSqlServer> StartAsync(CancellationToken cancellationToken)
    {
        var container = new PostgreSqlBuilder(Image).Build();
        try
        {
            await container.StartAsync(cancellationToken);
        }
        catch
        {
            await container.DisposeAsync();
            throw;
        }

        return new PostgreSqlServer(container);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
