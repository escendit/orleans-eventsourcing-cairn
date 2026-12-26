// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Reflection;

/// <summary>
/// The transaction horizon's own measures (ADR 0007 and ADR 0008): how long the oldest committed event held behind
/// the horizon has waited, and how old the oldest transaction holding it back is, for each partition this instance
/// holds.
/// </summary>
/// <remarks>
/// Both are observable gauges on the meter named <see cref="CairnRelayTelemetry.MeterName"/>, tagged with the relay's
/// name and the aggregate type only. A claim sets them after a read, and while the relay holds a batch it read, such as
/// while it retries the batch's publish, at most once per <c>TransactionHorizonOptions.PollMaxDelay</c>, whether or not
/// it has caught up with the horizon, and removes them when it ends, so only the instance that holds a partition
/// reports it. The transaction's age is reported only when the relay's role can see a transaction that holds an id:
/// other roles' sessions need <c>pg_read_all_stats</c>.
/// </remarks>
internal sealed class TransactionHorizonTelemetry
{
    private const string RelayNameTag = "cairn.relay.name";
    private const string AggregateTypeTag = "cairn.aggregate.type";

    private readonly ConcurrentDictionary<(string Relay, string AggregateType), HorizonMeasures> _measures = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="TransactionHorizonTelemetry"/> class.
    /// </summary>
    /// <param name="meterFactory">Creates the meter.</param>
    public TransactionHorizonTelemetry(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var version = typeof(TransactionHorizonTelemetry).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var meter = meterFactory.Create(new MeterOptions(CairnRelayTelemetry.MeterName) { Version = version });
        meter.CreateObservableGauge(
            "cairn.relay.horizon.held_event.age",
            () => Observe(measures => measures.HeldEventAge),
            "s",
            "How long the oldest committed event that the transaction horizon holds back has waited; 0 when none.");
        const string TransactionAgeDescription =
            "How old the oldest transaction that holds an id, and so holds the horizon back, is; only for the "
            + "transactions the relay's role can see.";
        meter.CreateObservableGauge(
            "cairn.relay.horizon.transaction.age",
            () => Observe(measures => measures.TransactionAge),
            "s",
            TransactionAgeDescription);
    }

    /// <summary>
    /// Records what a claim measured.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="heldEventAge">The held event's age in seconds; 0 when none is held back.</param>
    /// <param name="transactionAge">The transaction's age in seconds, or <see langword="null"/> when none is seen.</param>
    public void Measured(string relay, string aggregateType, double heldEventAge, double? transactionAge) =>
        _measures[(relay, aggregateType)] = new HorizonMeasures(heldEventAge, transactionAge);

    /// <summary>
    /// Stops reporting a partition, once its claim has ended.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    public void Released(string relay, string aggregateType) => _measures.TryRemove((relay, aggregateType), out _);

    private IEnumerable<Measurement<double>> Observe(Func<HorizonMeasures, double?> select)
    {
        foreach (var ((relay, aggregateType), measures) in _measures)
        {
            if (select(measures) is { } value)
            {
                yield return new Measurement<double>(
                    value,
                    new KeyValuePair<string, object?>(RelayNameTag, relay),
                    new KeyValuePair<string, object?>(AggregateTypeTag, aggregateType));
            }
        }
    }

    private sealed record HorizonMeasures(double HeldEventAge, double? TransactionAge);
}
