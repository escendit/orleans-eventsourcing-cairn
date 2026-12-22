// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Diagnostics;

using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The journal's spans, metrics, and logs, for an aggregate's appends and reads.
/// </summary>
/// <remarks>
/// <para>
/// One per silo. The spans come from <see cref="Source"/>, and the metrics from a meter named
/// <see cref="CairnTelemetry.MeterName"/>, created through the silo's <see cref="IMeterFactory"/>. Durations are
/// measured with the silo's <see cref="TimeProvider"/>.
/// </para>
/// <para>
/// Everything is tagged with the aggregate type, and never with the organization, the aggregate id, an event's data,
/// or an exception's message, which may hold any of them: a failure is named by its exception's type.
/// </para>
/// </remarks>
internal sealed partial class JournalTelemetry
{
    /// <summary>
    /// The name of the span of an append.
    /// </summary>
    public const string AppendActivityName = "cairn.journal.append";

    /// <summary>
    /// The name of the span of a read.
    /// </summary>
    public const string ReadActivityName = "cairn.journal.read";

    /// <summary>
    /// The source of the journal's spans. Static, as an <see cref="ActivitySource"/> has no factory.
    /// </summary>
    public static readonly ActivitySource Source = new(CairnTelemetry.ActivitySourceName, GetVersion());

    // OpenTelemetry's recommended boundaries for durations in seconds.
    private static readonly IReadOnlyList<double> DurationBoundaries =
        [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10];

    private static readonly IReadOnlyList<int> ReplayLengthBoundaries =
        [0, 1, 2, 5, 10, 25, 50, 100, 250, 500, 1_000, 2_500, 5_000, 10_000];

    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Counter<long> _appends;
    private readonly Counter<long> _conflicts;
    private readonly Histogram<double> _appendDuration;
    private readonly Histogram<int> _readEvents;
    private readonly Histogram<double> _readDuration;

    /// <summary>
    /// Initializes a new instance of the <see cref="JournalTelemetry"/> class.
    /// </summary>
    /// <param name="meterFactory">Creates the meter.</param>
    /// <param name="timeProvider">Times the operations.</param>
    /// <param name="logger">The logger.</param>
    public JournalTelemetry(IMeterFactory meterFactory, TimeProvider timeProvider, ILogger<JournalTelemetry> logger)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _timeProvider = timeProvider;
        _logger = logger;

        var meter = meterFactory.Create(new MeterOptions(CairnTelemetry.MeterName) { Version = GetVersion() });
        _appends = meter.CreateCounter<long>(
            "cairn.journal.appends",
            "{append}",
            "The appends to the journal that the store answered, by outcome.");
        _conflicts = meter.CreateCounter<long>(
            "cairn.journal.conflicts",
            "{conflict}",
            "The appends to the journal that lost a conflict: another writer appended first.");
        _appendDuration = meter.CreateHistogram(
            "cairn.journal.append.duration",
            "s",
            "The duration of the appends to the journal.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBoundaries });
        _readEvents = meter.CreateHistogram(
            "cairn.journal.read.events",
            "{event}",
            "The number of events an aggregate's state was read from: its replay length.",
            tags: null,
            new InstrumentAdvice<int> { HistogramBucketBoundaries = ReplayLengthBoundaries });
        _readDuration = meter.CreateHistogram(
            "cairn.journal.read.duration",
            "s",
            "The duration of the reads of an aggregate's state from the journal, upcasting and folding included.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBoundaries });
    }

    /// <summary>
    /// Starts an append to the store.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="eventCount">The number of events to append.</param>
    /// <returns>The append in progress.</returns>
    public JournalOperation StartAppend(string aggregateType, int eventCount)
    {
        var activity = Source.StartActivity(AppendActivityName, ActivityKind.Internal);
        activity?.SetTag(JournalTelemetryTags.AggregateType, aggregateType);
        activity?.SetTag(JournalTelemetryTags.EventCount, eventCount);
        return new JournalOperation(activity, _timeProvider.GetTimestamp(), aggregateType, ReadReason: null);
    }

    /// <summary>
    /// Ends an append the store answered.
    /// </summary>
    /// <param name="operation">The append.</param>
    /// <param name="eventCount">The number of events.</param>
    /// <param name="expectedVersion">The version they were appended after.</param>
    /// <param name="appended">
    /// <see langword="true"/> if they were appended; <see langword="false"/> if the append lost a conflict.
    /// </param>
    public void CompleteAppend(JournalOperation operation, int eventCount, int expectedVersion, bool appended)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var outcome = appended ? JournalTelemetryTags.Appended : JournalTelemetryTags.Conflict;
        var tags = new TagList
        {
            { JournalTelemetryTags.AggregateType, operation.AggregateType },
            { JournalTelemetryTags.AppendOutcome, outcome },
        };
        _appends.Add(1, tags);
        _appendDuration.Record(elapsed.TotalSeconds, tags);
        if (appended)
        {
            LogAppended(_logger, eventCount, operation.AggregateType, expectedVersion);
        }
        else
        {
            _conflicts.Add(1, new KeyValuePair<string, object?>(JournalTelemetryTags.AggregateType, operation.AggregateType));
            LogConflict(_logger, operation.AggregateType, expectedVersion);
        }

        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalTelemetryTags.AppendOutcome, outcome);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Ends an append the store failed.
    /// </summary>
    /// <param name="operation">The append.</param>
    /// <param name="exception">The error.</param>
    public void FailAppend(JournalOperation operation, Exception exception) =>
        Fail(operation, exception, _appendDuration);

    /// <summary>
    /// Starts a read of an aggregate's state.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="reason">Why the state is read.</param>
    /// <returns>The read in progress.</returns>
    public JournalOperation StartRead(string aggregateType, JournalReadReason reason)
    {
        var readReason = reason == JournalReadReason.Reload ? JournalTelemetryTags.Reload : JournalTelemetryTags.Activation;
        var activity = Source.StartActivity(ReadActivityName, ActivityKind.Internal);
        activity?.SetTag(JournalTelemetryTags.AggregateType, aggregateType);
        activity?.SetTag(JournalTelemetryTags.ReadReason, readReason);
        return new JournalOperation(activity, _timeProvider.GetTimestamp(), aggregateType, readReason);
    }

    /// <summary>
    /// Ends a read that folded the state.
    /// </summary>
    /// <param name="operation">The read.</param>
    /// <param name="eventCount">The number of events read.</param>
    public void CompleteRead(JournalOperation operation, int eventCount)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var tags = new TagList
        {
            { JournalTelemetryTags.AggregateType, operation.AggregateType },
            { JournalTelemetryTags.ReadReason, operation.ReadReason },
        };
        _readEvents.Record(eventCount, tags);
        _readDuration.Record(elapsed.TotalSeconds, tags);
        LogRead(_logger, eventCount, operation.AggregateType, operation.ReadReason, elapsed.TotalMilliseconds);
        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalTelemetryTags.EventCount, eventCount);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Ends a read that failed.
    /// </summary>
    /// <param name="operation">The read.</param>
    /// <param name="exception">The error.</param>
    public void FailRead(JournalOperation operation, Exception exception) =>
        Fail(operation, exception, _readDuration);

    /// <summary>
    /// Reports a command that lost a conflict on each of its attempts.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="attempts">The number of attempts.</param>
    public void ConflictsExhausted(string aggregateType, int attempts) =>
        LogConflictsExhausted(_logger, aggregateType, attempts);

    private static string? GetVersion() =>
        typeof(JournalTelemetry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    [LoggerMessage(
        EventId = 101,
        Level = LogLevel.Debug,
        Message = "Read {EventCount} event(s) of a '{AggregateType}' aggregate ({ReadReason}) in {ElapsedMilliseconds} ms.")]
    private static partial void LogRead(
        ILogger logger,
        int eventCount,
        string aggregateType,
        string? readReason,
        double elapsedMilliseconds);

    [LoggerMessage(
        EventId = 102,
        Level = LogLevel.Debug,
        Message = "Appended {EventCount} event(s) to a '{AggregateType}' aggregate after version {ExpectedVersion}.")]
    private static partial void LogAppended(ILogger logger, int eventCount, string aggregateType, int expectedVersion);

    [LoggerMessage(
        EventId = 103,
        Level = LogLevel.Information,
        Message = "An append to a '{AggregateType}' aggregate after version {ExpectedVersion} lost a conflict: another "
            + "writer appended first.")]
    private static partial void LogConflict(ILogger logger, string aggregateType, int expectedVersion);

    [LoggerMessage(
        EventId = 104,
        Level = LogLevel.Warning,
        Message = "A command on a '{AggregateType}' aggregate lost a conflict on each of its {Attempts} attempt(s).")]
    private static partial void LogConflictsExhausted(ILogger logger, string aggregateType, int attempts);

    private void Fail(JournalOperation operation, Exception exception, Histogram<double> duration)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var errorType = exception.GetType().FullName;
        var tags = new TagList
        {
            { JournalTelemetryTags.AggregateType, operation.AggregateType },
            { JournalTelemetryTags.ErrorType, errorType },
        };
        if (operation.ReadReason is { } readReason)
        {
            tags.Add(JournalTelemetryTags.ReadReason, readReason);
        }

        duration.Record(elapsed.TotalSeconds, tags);
        if (operation.Activity is { } activity)
        {
            // The status has no description: an exception's message may name the organization or the aggregate.
            activity.SetStatus(ActivityStatusCode.Error);
            activity.SetTag(JournalTelemetryTags.ErrorType, errorType);
            activity.Dispose();
        }
    }
}
