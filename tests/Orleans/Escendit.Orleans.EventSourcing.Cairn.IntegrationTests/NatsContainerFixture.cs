// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests;

using NATS.Client.Core;
using Testcontainers.Nats;
using Xunit;

/// <summary>
/// Runs one NATS server with JetStream in Docker for the tests of a class that relay to NATS (ADR 0012). Each test
/// uses JetStream streams and consumers of its own on it.
/// </summary>
public sealed class NatsContainerFixture : IAsyncLifetime
{
    /// <summary>
    /// The NATS server image, pinned by the digest of its multi-platform image index.
    /// </summary>
    internal const string Image =
        "docker.io/library/nats:2.15.4-alpine@sha256:fa092d225d8f01cf6a2e8dd0cb51f2dc9457a4cabc47996c18eb1c0bd79aa523";

    // JetStream is on: the builder starts the server with --jetstream.
    private readonly NatsContainer _container = new NatsBuilder(Image).Build();

    /// <summary>
    /// Creates a connection to the NATS server. The caller disposes it.
    /// </summary>
    /// <returns>The connection.</returns>
    public NatsConnection CreateConnection() => new(new NatsOpts { Url = _container.GetConnectionString() });

    /// <inheritdoc />
    public async ValueTask InitializeAsync() => await _container.StartAsync(TestContext.Current.CancellationToken);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
