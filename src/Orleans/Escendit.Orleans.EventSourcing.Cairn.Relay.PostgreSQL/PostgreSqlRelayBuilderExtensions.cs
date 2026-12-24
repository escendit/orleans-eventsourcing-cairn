// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;

using Npgsql;

/// <summary>
/// Reads the journal from PostgreSQL in a relay: <c>relay.UsePostgreSql("relay-db", postgres =>
/// postgres.UseTransactionHorizon())</c>.
/// </summary>
public static class PostgreSqlRelayBuilderExtensions
{
    /// <summary>
    /// Makes PostgreSQL the relay's provider, with the strategy <paramref name="configure"/> chooses.
    /// </summary>
    /// <remarks>
    /// The relay connects with the <see cref="NpgsqlDataSource"/> registered as a keyed service under
    /// <paramref name="dataSourceKey"/>, never the silo's: register it yourself, with the relay's own role, such as
    /// <c>services.AddNpgsqlDataSource(connectionString, serviceKey: "relay-db")</c>. Grant the role with
    /// <c>Create.RelayAccess</c> in your migrations.
    /// </remarks>
    /// <param name="relay">The relay.</param>
    /// <param name="dataSourceKey">The service key of the relay's <see cref="NpgsqlDataSource"/>.</param>
    /// <param name="configure">Chooses the strategy, such as <see cref="PostgreSqlRelayBuilder.UseTransactionHorizon"/>.</param>
    /// <returns>The same relay builder, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="dataSourceKey"/> is empty or white space.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="configure"/> chooses no strategy, or the relay has a provider already.
    /// </exception>
    public static JournalRelayBuilder UsePostgreSql(
        this JournalRelayBuilder relay,
        string dataSourceKey,
        Action<PostgreSqlRelayBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(relay);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataSourceKey);
        ArgumentNullException.ThrowIfNull(configure);

        var postgres = new PostgreSqlRelayBuilder(relay, dataSourceKey);
        configure(postgres);
        if (!postgres.HasStrategy)
        {
            throw new InvalidOperationException(
                $"The relay '{relay.Name}' uses PostgreSQL with no strategy: call postgres.UseTransactionHorizon().");
        }

        return relay;
    }
}
