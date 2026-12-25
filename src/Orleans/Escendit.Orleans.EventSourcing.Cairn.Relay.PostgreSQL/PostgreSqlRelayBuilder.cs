// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL;

using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

/// <summary>
/// Chooses the strategy a relay reads PostgreSQL with, in
/// <see cref="PostgreSqlRelayBuilderExtensions.UsePostgreSql"/>: <see cref="UseTransactionHorizon"/>, the only one in
/// version 2.
/// </summary>
public sealed class PostgreSqlRelayBuilder
{
    private readonly JournalRelayBuilder _relay;
    private readonly string _dataSourceKey;

    /// <summary>
    /// Initializes a new instance of the <see cref="PostgreSqlRelayBuilder"/> class.
    /// </summary>
    /// <param name="relay">The relay.</param>
    /// <param name="dataSourceKey">The key of the relay's <see cref="NpgsqlDataSource"/>.</param>
    internal PostgreSqlRelayBuilder(JournalRelayBuilder relay, string dataSourceKey)
    {
        _relay = relay;
        _dataSourceKey = dataSourceKey;
    }

    /// <summary>
    /// Gets a value indicating whether a strategy is chosen.
    /// </summary>
    /// <value><see langword="true"/> once a strategy is chosen.</value>
    internal bool HasStrategy { get; private set; }

    /// <summary>
    /// Reads each aggregate type's journal table below the transaction horizon, in <c>(transaction_id, position)</c>
    /// order, which never skips an event that commits late (see ADR 0007). Its ordering is
    /// <see cref="Strategies.RelayOrdering.PerPartition"/>, one partition per aggregate type.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each aggregate type is claimed with a session advisory lock on a connection of its own, which also reads the
    /// events and writes the checkpoints in <c>relays.checkpoints</c>. It needs a session connection to the primary:
    /// a pooler that hands out connections per transaction, such as PgBouncer in transaction mode, breaks the lock.
    /// </para>
    /// <para>
    /// The horizon waits for the oldest transaction that holds an id in the whole server, so a long transaction makes
    /// the relay late, never makes it skip an event.
    /// </para>
    /// </remarks>
    /// <param name="configure">Configures the options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="InvalidOperationException">The relay has a strategy already.</exception>
    public PostgreSqlRelayBuilder UseTransactionHorizon(Action<TransactionHorizonOptions>? configure = null)
    {
        var name = _relay.Name;
        var dataSourceKey = _dataSourceKey;
        _relay.UseStrategy(services => new TransactionHorizonStrategy(
            services.GetRequiredKeyedService<NpgsqlDataSource>(dataSourceKey),
            services.GetRequiredService<IOptionsMonitor<TransactionHorizonOptions>>().Get(name),
            services.GetService<TimeProvider>() ?? TimeProvider.System,
            services.GetRequiredService<TransactionHorizonTelemetry>()));
        _relay.Services.AddMetrics();
        _relay.Services.TryAddSingleton(services =>
            new TransactionHorizonTelemetry(services.GetRequiredService<IMeterFactory>()));
        var options = _relay.Services.AddOptions<TransactionHorizonOptions>(name);
        if (configure is not null)
        {
            options.Configure(configure);
        }

        _relay.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<TransactionHorizonOptions>, TransactionHorizonOptionsValidator>());
        HasStrategy = true;
        return this;
    }
}
