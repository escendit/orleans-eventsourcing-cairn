// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Captures Cairn's spans, metrics, and logs for one test, apart from every other test running at the same time.
/// </summary>
/// <remarks>
/// Metrics are captured only from the instruments of one <see cref="IMeterFactory"/>: the capture's own, or a silo's.
/// Spans are captured only under the capture's root activity, which is current from the capture's creation on, in
/// the test's async flow; spans in a silo, where that flow doesn't reach, aren't captured.
/// </remarks>
internal sealed class TelemetryCapture : IDisposable
{
    /// <summary>
    /// How long every operation of <see cref="Telemetry"/> takes, by its clock.
    /// </summary>
    public static readonly TimeSpan Step = TimeSpan.FromMilliseconds(250);

    private readonly ServiceProvider? _services;
    private readonly ILoggerFactory _loggers;
    private readonly RecordingLoggerProvider _logs = new();
    private readonly MeterListener _meterListener;
    private readonly ActivityListener _activityListener;
    private readonly Activity _root;
    private readonly ConcurrentQueue<CapturedMeasurement> _measurements = new();
    private readonly ConcurrentQueue<Activity> _activities = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="TelemetryCapture"/> class, with a meter factory of its own.
    /// </summary>
    public TelemetryCapture()
        : this(null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TelemetryCapture"/> class, for the metrics of a meter factory.
    /// </summary>
    /// <param name="meterFactory">The meter factory, or <see langword="null"/> for one of the capture's own.</param>
    public TelemetryCapture(IMeterFactory? meterFactory)
    {
        if (meterFactory is null)
        {
            _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
            meterFactory = _services.GetRequiredService<IMeterFactory>();
        }

        MeterFactory = meterFactory;
        _loggers = LoggerFactory.Create(logging => logging.AddProvider(_logs).SetMinimumLevel(LogLevel.Trace));
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (ReferenceEquals(instrument.Meter.Scope, MeterFactory))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };
        _meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Record(instrument, value, tags));
        _meterListener.Start();

        _root = new Activity("cairn-telemetry-test");
        _root.SetIdFormat(ActivityIdFormat.W3C);
        _root.Start();
        var traceId = _root.TraceId;
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == CairnTelemetry.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (IsInTrace(activity, traceId))
                {
                    _activities.Enqueue(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(_activityListener);
        Telemetry = new JournalTelemetry(
            MeterFactory,
            new SteppingTimeProvider(Step),
            _loggers.CreateLogger<JournalTelemetry>());
    }

    /// <summary>
    /// Gets the meter factory whose metrics are captured.
    /// </summary>
    /// <value>The meter factory.</value>
    public IMeterFactory MeterFactory { get; }

    /// <summary>
    /// Gets the span the test runs under: a span in its trace, or linked to it, is captured.
    /// </summary>
    /// <value>The root span's context.</value>
    public ActivityContext Context => _root.Context;

    /// <summary>
    /// Gets the journal telemetry on the capture's meter factory, with a clock that takes <see cref="Step"/> per
    /// operation, and a logger that the capture records.
    /// </summary>
    /// <value>The telemetry.</value>
    public JournalTelemetry Telemetry { get; }

    /// <summary>
    /// Gets the spans stopped so far, in order.
    /// </summary>
    /// <value>The spans.</value>
    public IReadOnlyList<Activity> Activities => [.. _activities];

    /// <summary>
    /// Gets the measurements recorded so far, in order.
    /// </summary>
    /// <value>The measurements.</value>
    public IReadOnlyList<CapturedMeasurement> Measurements => [.. _measurements];

    /// <summary>
    /// Gets the log entries <see cref="Telemetry"/> wrote so far, in order.
    /// </summary>
    /// <value>The entries.</value>
    public IReadOnlyList<(string Category, LogLevel Level, string Message)> Logs => _logs.Entries;

    /// <summary>
    /// Gets the measurements of one instrument.
    /// </summary>
    /// <param name="instrument">The instrument's name.</param>
    /// <returns>Its measurements, in order.</returns>
    public IReadOnlyList<CapturedMeasurement> Of(string instrument) =>
        [.. _measurements.Where(measurement => measurement.Instrument == instrument)];

    /// <summary>
    /// Collects the observable instruments now, as a metrics exporter would, and records what they report.
    /// </summary>
    public void Observe() => _meterListener.RecordObservableInstruments();

    /// <inheritdoc />
    public void Dispose()
    {
        _activityListener.Dispose();
        _root.Dispose();
        _meterListener.Dispose();
        _loggers.Dispose();
        _logs.Dispose();
        _services?.Dispose();
    }

    // A background snapshot write is a trace of its own, linked to the read that queued it.
    private static bool IsInTrace(Activity activity, ActivityTraceId traceId)
    {
        if (activity.TraceId == traceId)
        {
            return true;
        }

        foreach (var link in activity.Links)
        {
            if (link.Context.TraceId == traceId)
            {
                return true;
            }
        }

        return false;
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        where T : struct, IConvertible
    {
        Dictionary<string, object?> captured = [];
        foreach (var tag in tags)
        {
            captured[tag.Key] = tag.Value;
        }

        _measurements.Enqueue(new CapturedMeasurement(
            instrument.Meter.Name,
            instrument.Name,
            value.ToDouble(System.Globalization.CultureInfo.InvariantCulture),
            captured));
    }
}
