// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Captures the relay's spans and metrics for one test, apart from every other test running at the same time.
/// </summary>
/// <remarks>
/// Metrics are captured only from the instruments of the capture's own <see cref="IMeterFactory"/>. Spans are captured
/// only under the capture's root activity, which is current from the capture's creation on, in the test's async flow.
/// </remarks>
internal sealed class RelayTelemetryCapture : IDisposable
{
    private readonly ServiceProvider _services;
    private readonly MeterListener _meterListener;
    private readonly ActivityListener _activityListener;
    private readonly Activity _root;
    private readonly ConcurrentQueue<Measurement> _measurements = new();
    private readonly ConcurrentQueue<Activity> _activities = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RelayTelemetryCapture"/> class.
    /// </summary>
    /// <param name="timeProvider">The clock the relay's telemetry measures with.</param>
    public RelayTelemetryCapture(TimeProvider timeProvider)
    {
        _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = _services.GetRequiredService<IMeterFactory>();
        Telemetry = new JournalRelayTelemetry(meterFactory, timeProvider);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, meterFactory))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.Start();

        _root = new Activity("relay-telemetry-capture");
        _root.SetIdFormat(ActivityIdFormat.W3C);
        _root.Start();
        var traceId = _root.TraceId;
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CairnRelayTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
                options.Parent.TraceId == traceId ? ActivitySamplingResult.AllDataAndRecorded : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                if (activity.TraceId == traceId)
                {
                    _activities.Enqueue(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(_activityListener);
    }

    /// <summary>
    /// Gets the telemetry to give the relay.
    /// </summary>
    /// <value>The telemetry.</value>
    public JournalRelayTelemetry Telemetry { get; }

    /// <summary>
    /// Gets the spans that ended, in order.
    /// </summary>
    /// <value>The spans.</value>
    public IReadOnlyList<Activity> Activities => [.. _activities];

    /// <summary>
    /// Returns the measurements of an instrument, in order.
    /// </summary>
    /// <param name="name">The instrument's name.</param>
    /// <returns>The measurements.</returns>
    public IReadOnlyList<Measurement> Measurements(string name) =>
        [.. _measurements.Where(measurement => measurement.Name == name)];

    /// <inheritdoc />
    public void Dispose()
    {
        _activityListener.Dispose();
        _root.Dispose();
        _meterListener.Dispose();
        _services.Dispose();
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        where T : struct
    {
        Dictionary<string, object?> captured = new(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            captured[tag.Key] = tag.Value;
        }

        _measurements.Enqueue(new Measurement(instrument.Name, Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture), captured));
    }

    /// <summary>
    /// One measurement.
    /// </summary>
    /// <param name="Name">The instrument's name.</param>
    /// <param name="Value">The value.</param>
    /// <param name="Tags">The tags.</param>
    public sealed record Measurement(string Name, double Value, IReadOnlyDictionary<string, object?> Tags);
}
