// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Captures the measurements of Cairn's meter on one silo, apart from every other silo running at the same time: only
/// the instruments of the silo's own <see cref="IMeterFactory"/> are listened to.
/// </summary>
public sealed class SiloMetricsCapture : IDisposable
{
    private readonly MeterListener _listener;
    private readonly ConcurrentQueue<(string Instrument, double Value, IReadOnlyDictionary<string, object?> Tags)> _measurements = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="SiloMetricsCapture"/> class.
    /// </summary>
    /// <param name="silo">The silo.</param>
    public SiloMetricsCapture(AggregateSilo silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        var meterFactory = silo.Cluster.Silos[0].ServiceProvider.GetRequiredService<IMeterFactory>();
        _listener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meterFactory)
                    && instrument.Meter.Name == CairnTelemetry.MeterName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _listener.Start();
    }

    /// <summary>
    /// Gets every measurement recorded so far, in order.
    /// </summary>
    /// <value>The measurements.</value>
    public IReadOnlyList<(string Instrument, double Value, IReadOnlyDictionary<string, object?> Tags)> Measurements =>
        [.. _measurements];

    /// <summary>
    /// Gets the measurements of one instrument.
    /// </summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>Its measurements, in order.</returns>
    public IReadOnlyList<(double Value, IReadOnlyDictionary<string, object?> Tags)> Of(string instrument) =>
        [.. _measurements.Where(measurement => measurement.Instrument == instrument)
            .Select(measurement => (measurement.Value, measurement.Tags))];

    /// <inheritdoc />
    public void Dispose() => _listener.Dispose();

    private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        Dictionary<string, object?> captured = [];
        foreach (var tag in tags)
        {
            captured[tag.Key] = tag.Value;
        }

        _measurements.Enqueue((instrument.Name, value, captured));
    }
}
