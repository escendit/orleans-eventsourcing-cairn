// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

/// <summary>
/// Tests how <c>UsePostgreSql</c> registers the transaction horizon: on the relay's own keyed data source, with one
/// strategy, and named options.
/// </summary>
public class PostgreSqlRelayBuilderExtensionsTests
{
    private const string ConnectionString = "Host=localhost;Database=relay;Username=cairn_relay";

    /// <summary>
    /// The transaction horizon is the relay's strategy, on the data source registered under the key, and its
    /// ordering is one order per aggregate type.
    /// </summary>
    [Fact]
    public void GivenTransactionHorizonWhenAddingARelayThenItIsTheStrategyOnTheKeyedDataSource()
    {
        using var provider = new ServiceCollection()
            .AddKeyedSingleton("relay-db", (_, _) => NpgsqlDataSource.Create(ConnectionString))
            .AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new NothingPublisher())
                .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()))
            .BuildServiceProvider();

        var strategy = provider.GetRequiredKeyedService<IJournalRelayStrategy>("orders-to-streams");

        Assert.Equal(RelayOrdering.PerPartition, strategy.Ordering);
    }

    /// <summary>
    /// Choosing no strategy is an error.
    /// </summary>
    [Fact]
    public void GivenNoStrategyWhenUsingPostgreSqlThenThrows()
    {
        var services = new ServiceCollection();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new NothingPublisher())
                .UsePostgreSql("relay-db", _ => { })));

        Assert.Contains("UseTransactionHorizon", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relay has one strategy: a second is an error.
    /// </summary>
    [Fact]
    public void GivenSecondStrategyWhenUsingPostgreSqlThenThrows()
    {
        var services = new ServiceCollection();

        Assert.Throws<InvalidOperationException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new NothingPublisher())
                .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon().UseTransactionHorizon())));
    }

    /// <summary>
    /// The relay needs a data source key of its own: it never falls back to an unkeyed data source, which may be
    /// the silo's.
    /// </summary>
    /// <param name="key">The key.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GivenEmptyDataSourceKeyWhenUsingPostgreSqlThenThrows(string key)
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentException>(() =>
            services.AddCairnRelay("orders-to-streams", relay => relay
                .WithPublisher(_ => new NothingPublisher())
                .UsePostgreSql(key, postgres => postgres.UseTransactionHorizon())));
    }

    private sealed class NothingPublisher : IJournalEventPublisher
    {
        public Task PublishAsync(string aggregateType, IReadOnlyList<RelayedEvent> events, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
