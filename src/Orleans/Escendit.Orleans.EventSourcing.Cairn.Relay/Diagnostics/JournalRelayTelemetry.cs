// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Diagnostics;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;

/// <summary>
/// The relay loop's spans and metrics: publishes, their batch sizes, retries, and the lag between an event's
/// <c>recorded_at</c> and its publish (ADR 0007).
/// </summary>
/// <remarks>
/// <para>
/// One per host, shared by its relays. The spans come from <see cref="Source"/>, and the metrics from a meter named
/// <see cref="CairnRelayTelemetry.MeterName"/>, created through the host's <see cref="IMeterFactory"/>. Durations and
/// the lag are measured with the host's <see cref="TimeProvider"/>.
/// </para>
/// <para>
/// Everything is tagged with the relay's name and the aggregate type, and never with the organization, the aggregate
/// id, an event's data, or an exception's message, which may hold any of them: a failure is named by its exception's
/// type.
/// </para>
/// </remarks>
internal sealed class JournalRelayTelemetry
{
    /// <summary>
    /// The name of the span of one publish attempt.
    /// </summary>
    public const string PublishActivityName = "cairn.relay.publish";

    /// <summary>
    /// The source of the relay's spans. Static, as an <see cref="ActivitySource"/> has no factory.
    /// </summary>
    public static readonly ActivitySource Source = new(CairnRelayTelemetry.ActivitySourceName, GetVersion());

    // OpenTelemetry's recommended boundaries for durations in seconds.
    private static readonly IReadOnlyList<double> DurationBoundaries =
        [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];

    // From a few milliseconds behind to an hour: a relay that's caught up, and one held back by a long transaction.
    private static readonly IReadOnlyList<double> LagBoundaries =
        [0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 300, 900, 3_600];

    private static readonly IReadOnlyList<int> BatchSizeBoundaries =
        [1, 2, 5, 10, 25, 50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000];

    private readonly TimeProvider _timeProvider;
    private readonly Counter<long> _publishes;
    private readonly Histogram<double> _publishDuration;
    private readonly Counter<long> _retries;
    private readonly Histogram<int> _batchEvents;
    private readonly Counter<long> _events;
    private readonly Histogram<double> _lag;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalRelayTelemetry"/> class.
    /// </summary>
    /// <param name="meterFactory">Creates the meter.</param>
    /// <param name="timeProvider">Times the publishes, and measures the lag.</param>
    public JournalRelayTelemetry(IMeterFactory meterFactory, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;

        var meter = meterFactory.Create(new MeterOptions(CairnRelayTelemetry.MeterName) { Version = GetVersion() });
        _publishes = meter.CreateCounter<long>(
            "cairn.relay.publishes",
            "{publish}",
            "The relay's publishes to the broker, each attempt, by outcome.");
        _publishDuration = meter.CreateHistogram(
            "cairn.relay.publish.duration",
            "s",
            "The duration of the relay's publishes to the broker, each attempt.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBoundaries });
        _retries = meter.CreateCounter<long>(
            "cairn.relay.retries",
            "{retry}",
            "The relay's publishes that are tried again, after one that failed.");
        _batchEvents = meter.CreateHistogram(
            "cairn.relay.batch.events",
            "{event}",
            "The number of events in each batch the relay published.",
            tags: null,
            new InstrumentAdvice<int> { HistogramBucketBoundaries = BatchSizeBoundaries });
        _events = meter.CreateCounter<long>(
            "cairn.relay.events",
            "{event}",
            "The events the relay published.");
        _lag = meter.CreateHistogram(
            "cairn.relay.lag",
            "s",
            "The time from an event's recorded_at to its publish, for each event the relay published.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = LagBoundaries });
    }

    /// <summary>
    /// Starts one attempt to publish a batch.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="eventCount">The number of events.</param>
    /// <returns>The attempt in progress.</returns>
    public PublishOperation StartPublish(string relay, string aggregateType, int eventCount)
    {
        var activity = Source.StartActivity(PublishActivityName, ActivityKind.Producer);
        activity?.SetTag(JournalRelayTelemetryTags.RelayName, relay);
        activity?.SetTag(JournalRelayTelemetryTags.AggregateType, aggregateType);
        activity?.SetTag(JournalRelayTelemetryTags.EventCount, eventCount);
        return new PublishOperation(activity, _timeProvider.GetTimestamp(), relay, aggregateType);
    }

    /// <summary>
    /// Ends an attempt the broker took: every event is published.
    /// </summary>
    /// <param name="operation">The attempt.</param>
    /// <param name="events">The events published.</param>
    public void CompletePublish(PublishOperation operation, IReadOnlyList<RelayedEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var now = _timeProvider.GetUtcNow();
        var tags = Tags(operation);
        var outcome = tags;
        outcome.Add(JournalRelayTelemetryTags.PublishOutcome, JournalRelayTelemetryTags.Published);
        _publishes.Add(1, outcome);
        _publishDuration.Record(elapsed.TotalSeconds, outcome);
        _batchEvents.Record(events.Count, tags);
        _events.Add(events.Count, tags);
        foreach (var relayedEvent in events)
        {
            _lag.Record(Math.Max(0, (now - relayedEvent.RecordedAt).TotalSeconds), tags);
        }

        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalRelayTelemetryTags.PublishOutcome, JournalRelayTelemetryTags.Published);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Ends an attempt the publisher failed.
    /// </summary>
    /// <param name="operation">The attempt.</param>
    /// <param name="exception">The error.</param>
    public void FailPublish(PublishOperation operation, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var errorType = exception.GetType().FullName;
        var tags = Tags(operation);
        tags.Add(JournalRelayTelemetryTags.PublishOutcome, JournalRelayTelemetryTags.Failed);
        tags.Add(JournalRelayTelemetryTags.ErrorType, errorType);
        _publishes.Add(1, tags);
        _publishDuration.Record(elapsed.TotalSeconds, tags);
        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalRelayTelemetryTags.PublishOutcome, JournalRelayTelemetryTags.Failed);
            activity.SetTag(JournalRelayTelemetryTags.ErrorType, errorType);

            // The exception's type, never its message, which may hold the event's data.
            activity.SetStatus(ActivityStatusCode.Error, errorType);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Counts a batch tried again after an attempt failed.
    /// </summary>
    /// <param name="relay">The relay's name.</param>
    /// <param name="aggregateType">The aggregate type.</param>
    public void Retried(string relay, string aggregateType) =>
        _retries.Add(1, Tags(relay, aggregateType));

    private static TagList Tags(PublishOperation operation) => Tags(operation.Relay, operation.AggregateType);

    private static TagList Tags(string relay, string aggregateType) =>
        new()
        {
            { JournalRelayTelemetryTags.RelayName, relay },
            { JournalRelayTelemetryTags.AggregateType, aggregateType },
        };

    private static string? GetVersion() =>
        typeof(JournalRelayTelemetry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
}
