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
    /// The name of the span of a snapshot read.
    /// </summary>
    public const string SnapshotReadActivityName = "cairn.snapshot.read";

    /// <summary>
    /// The name of the span of a snapshot write.
    /// </summary>
    public const string SnapshotWriteActivityName = "cairn.snapshot.write";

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
    private readonly Counter<long> _snapshotReads;
    private readonly Histogram<double> _snapshotReadDuration;
    private readonly Counter<long> _snapshotWrites;
    private readonly Histogram<double> _snapshotWriteDuration;
    private readonly Meter _meter;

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

        var meter = _meter = meterFactory.Create(new MeterOptions(CairnTelemetry.MeterName) { Version = GetVersion() });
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
        _snapshotReads = meter.CreateCounter<long>(
            "cairn.snapshot.reads",
            "{read}",
            "The reads of an aggregate's snapshot, by outcome: used, or why it was ignored.");
        _snapshotReadDuration = meter.CreateHistogram(
            "cairn.snapshot.read.duration",
            "s",
            "The duration of the reads of an aggregate's snapshot, deserialization included.",
            tags: null,
            new InstrumentAdvice<double> { HistogramBucketBoundaries = DurationBoundaries });
        _snapshotWrites = meter.CreateCounter<long>(
            "cairn.snapshot.writes",
            "{write}",
            "The snapshot writes, by reason and outcome: written, failed, or dropped.");
        _snapshotWriteDuration = meter.CreateHistogram(
            "cairn.snapshot.write.duration",
            "s",
            "The duration of the snapshot writes the store answered or failed.",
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
    /// <param name="eventCount">The number of events read: after the snapshot, when it started from one.</param>
    /// <param name="fromSnapshot">Whether it started from a snapshot, rather than from the stream's first event.</param>
    public void CompleteRead(JournalOperation operation, int eventCount, bool fromSnapshot)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var source = fromSnapshot ? JournalTelemetryTags.Snapshot : JournalTelemetryTags.Journal;
        var tags = new TagList
        {
            { JournalTelemetryTags.AggregateType, operation.AggregateType },
            { JournalTelemetryTags.ReadReason, operation.ReadReason },
            { JournalTelemetryTags.ReadSource, source },
        };
        _readEvents.Record(eventCount, tags);
        _readDuration.Record(elapsed.TotalSeconds, tags);
        LogRead(_logger, eventCount, operation.AggregateType, operation.ReadReason, elapsed.TotalMilliseconds);
        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalTelemetryTags.EventCount, eventCount);
            activity.SetTag(JournalTelemetryTags.ReadSource, source);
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

    /// <summary>
    /// Starts a read of an aggregate's snapshot, under the read of its state.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <returns>The snapshot read in progress.</returns>
    public SnapshotOperation StartSnapshotRead(string aggregateType)
    {
        var activity = Source.StartActivity(SnapshotReadActivityName, ActivityKind.Internal);
        activity?.SetTag(JournalTelemetryTags.AggregateType, aggregateType);
        return new SnapshotOperation(activity, _timeProvider.GetTimestamp(), aggregateType, Reason: null);
    }

    /// <summary>
    /// Ends a read of an aggregate's snapshot: it's used, or ignored, and the aggregate is read from its first event.
    /// </summary>
    /// <param name="operation">The snapshot read.</param>
    /// <param name="outcome">How it ended.</param>
    /// <param name="exception">
    /// The error, for a snapshot that couldn't be read or deserialized, or whose read was cancelled; its message isn't
    /// reported, as it may name the organization or the aggregate.
    /// </param>
    public void CompleteSnapshotRead(SnapshotOperation operation, SnapshotReadOutcome outcome, Exception? exception = null)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var value = Tag(outcome);
        var errorType = exception?.GetType().FullName;
        var tags = new TagList
        {
            { JournalTelemetryTags.AggregateType, operation.AggregateType },
            { JournalTelemetryTags.SnapshotReadOutcome, value },
        };
        if (errorType is not null)
        {
            tags.Add(JournalTelemetryTags.ErrorType, errorType);
        }

        _snapshotReads.Add(1, tags);
        _snapshotReadDuration.Record(elapsed.TotalSeconds, tags);
        switch (outcome)
        {
            case SnapshotReadOutcome.Failed:
                LogSnapshotReadFailed(_logger, operation.AggregateType, errorType);
                break;
            case SnapshotReadOutcome.Unreadable:
                LogSnapshotUnreadable(_logger, operation.AggregateType, errorType ?? "null");
                break;
            case SnapshotReadOutcome.StateMismatch or SnapshotReadOutcome.EventMismatch:
                LogSnapshotIgnored(_logger, operation.AggregateType, outcome);
                break;
            default:
                break;
        }

        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalTelemetryTags.SnapshotReadOutcome, value);
            if (errorType is not null)
            {
                activity.SetTag(JournalTelemetryTags.ErrorType, errorType);
            }

            if (outcome is SnapshotReadOutcome.Failed or SnapshotReadOutcome.Cancelled)
            {
                activity.SetStatus(ActivityStatusCode.Error);
            }

            activity.Dispose();
        }
    }

    /// <summary>
    /// Starts a write of an aggregate's snapshot to the store.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="reason">Why the snapshot is written.</param>
    /// <param name="link">
    /// The span the write was queued under, for a background write, which runs outside of it; or the default, for none.
    /// </param>
    /// <returns>The snapshot write in progress.</returns>
    public SnapshotOperation StartSnapshotWrite(string aggregateType, SnapshotWriteReason reason, ActivityContext link = default)
    {
        IEnumerable<ActivityLink>? links = link == default ? null : [new ActivityLink(link)];
        var activity = Source.StartActivity(
            SnapshotWriteActivityName,
            ActivityKind.Internal,
            parentContext: default,
            tags: null,
            links);
        activity?.SetTag(JournalTelemetryTags.AggregateType, aggregateType);
        activity?.SetTag(JournalTelemetryTags.SnapshotReason, Tag(reason));
        return new SnapshotOperation(activity, _timeProvider.GetTimestamp(), aggregateType, reason);
    }

    /// <summary>
    /// Ends a snapshot write the store answered: it wrote the snapshot, had it or a later one already, or has no event
    /// at its version.
    /// </summary>
    /// <param name="operation">The snapshot write.</param>
    public void CompleteSnapshotWrite(SnapshotOperation operation)
    {
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var reason = Tag(operation.Reason);
        _snapshotWrites.Add(1, WriteTags(operation.AggregateType, reason, JournalTelemetryTags.Written));
        _snapshotWriteDuration.Record(
            elapsed.TotalSeconds,
            new TagList
            {
                { JournalTelemetryTags.AggregateType, operation.AggregateType },
                { JournalTelemetryTags.SnapshotReason, reason },
            });
        if (operation.Activity is { } activity)
        {
            activity.SetTag(JournalTelemetryTags.SnapshotWriteOutcome, JournalTelemetryTags.Written);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Ends a snapshot write the store failed, or that the silo's stop cancelled. The command or read it followed
    /// isn't affected.
    /// </summary>
    /// <param name="operation">The snapshot write.</param>
    /// <param name="exception">The error, whose message isn't reported.</param>
    /// <param name="dropped">
    /// <see langword="true"/> if the silo's stop cancelled it, so it's counted as dropped, and not logged on its own.
    /// </param>
    public void FailSnapshotWrite(SnapshotOperation operation, Exception exception, bool dropped = false)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var elapsed = _timeProvider.GetElapsedTime(operation.StartedAt);
        var reason = Tag(operation.Reason);
        var errorType = exception.GetType().FullName;
        var outcome = dropped ? JournalTelemetryTags.Dropped : JournalTelemetryTags.Failed;
        var counted = WriteTags(operation.AggregateType, reason, outcome);
        counted.Add(JournalTelemetryTags.ErrorType, errorType);
        _snapshotWrites.Add(1, counted);
        _snapshotWriteDuration.Record(
            elapsed.TotalSeconds,
            new TagList
            {
                { JournalTelemetryTags.AggregateType, operation.AggregateType },
                { JournalTelemetryTags.SnapshotReason, reason },
                { JournalTelemetryTags.ErrorType, errorType },
            });
        if (!dropped)
        {
            LogSnapshotWriteFailed(_logger, operation.AggregateType, errorType);
        }

        if (operation.Activity is { } activity)
        {
            // The status has no description: an exception's message may name the organization or the aggregate.
            activity.SetStatus(ActivityStatusCode.Error);
            activity.SetTag(JournalTelemetryTags.SnapshotWriteOutcome, outcome);
            activity.SetTag(JournalTelemetryTags.ErrorType, errorType);
            activity.Dispose();
        }
    }

    /// <summary>
    /// Reports a state that couldn't be serialized as a snapshot, so nothing is written. The command or read it
    /// followed isn't affected.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    /// <param name="reason">Why the snapshot was to be written.</param>
    /// <param name="exception">The error, whose message isn't logged: it may name the organization or the aggregate.</param>
    public void SnapshotSerializationFailed(string aggregateType, SnapshotWriteReason reason, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var errorType = exception.GetType().FullName;
        var tags = WriteTags(aggregateType, Tag(reason), JournalTelemetryTags.Failed);
        tags.Add(JournalTelemetryTags.ErrorType, errorType);
        _snapshotWrites.Add(1, tags);
        LogSnapshotWriteFailed(_logger, aggregateType, errorType);
    }

    /// <summary>
    /// Reports a background snapshot write that was dropped because the queue was full or stopped.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    public void SnapshotWriteDropped(string aggregateType)
    {
        _snapshotWrites.Add(1, WriteTags(aggregateType, JournalTelemetryTags.Read, JournalTelemetryTags.Dropped));
        LogSnapshotWriteDropped(_logger, aggregateType);
    }

    /// <summary>
    /// Reports the background snapshot writes dropped when the silo stopped before they ran.
    /// </summary>
    /// <param name="aggregateTypes">The aggregate type of each write dropped.</param>
    public void SnapshotsDroppedAtShutdown(IReadOnlyCollection<string> aggregateTypes)
    {
        ArgumentNullException.ThrowIfNull(aggregateTypes);
        foreach (var aggregateType in aggregateTypes)
        {
            _snapshotWrites.Add(1, WriteTags(aggregateType, JournalTelemetryTags.Read, JournalTelemetryTags.Dropped));
        }

        LogSnapshotsDroppedAtShutdown(_logger, aggregateTypes.Count);
    }

    /// <summary>
    /// Reports the length of the silo's queue of background snapshot writes, whenever the metrics are collected.
    /// </summary>
    /// <param name="length">Returns the number of writes queued, and not yet taken by a writer.</param>
    public void ObserveSnapshotQueue(Func<int> length)
    {
        ArgumentNullException.ThrowIfNull(length);
        _meter.CreateObservableUpDownCounter(
            "cairn.snapshot.queue.length",
            length,
            "{write}",
            "The background snapshot writes queued on the silo, and not yet taken by a writer.");
    }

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

    [LoggerMessage(
        EventId = 105,
        Level = LogLevel.Warning,
        Message = "The snapshot of a '{AggregateType}' aggregate couldn't be read ({ErrorType}), so it's read from its "
            + "first event.")]
    private static partial void LogSnapshotReadFailed(ILogger logger, string aggregateType, string? errorType);

    [LoggerMessage(
        EventId = 106,
        Level = LogLevel.Warning,
        Message = "The snapshot of a '{AggregateType}' aggregate isn't a state of this build ({ErrorType}), so it's read "
            + "from its first event.")]
    private static partial void LogSnapshotUnreadable(ILogger logger, string aggregateType, string errorType);

    [LoggerMessage(
        EventId = 107,
        Level = LogLevel.Debug,
        Message = "The snapshot of a '{AggregateType}' aggregate is ignored ({Status}), so it's read from its first event.")]
    private static partial void LogSnapshotIgnored(ILogger logger, string aggregateType, SnapshotReadOutcome status);

    [LoggerMessage(
        EventId = 108,
        Level = LogLevel.Warning,
        Message = "A snapshot of a '{AggregateType}' aggregate couldn't be written ({ErrorType}). Its events are stored; "
            + "the next read or command tries again.")]
    private static partial void LogSnapshotWriteFailed(ILogger logger, string aggregateType, string? errorType);

    [LoggerMessage(
        EventId = 109,
        Level = LogLevel.Warning,
        Message = "A snapshot write of a '{AggregateType}' aggregate was dropped: the queue of background writes is full "
            + "or stopped. The aggregate's next read queues it again.")]
    private static partial void LogSnapshotWriteDropped(ILogger logger, string aggregateType);

    [LoggerMessage(
        EventId = 110,
        Level = LogLevel.Warning,
        Message = "The silo stopped before {Count} background snapshot write(s) ran; they were dropped.")]
    private static partial void LogSnapshotsDroppedAtShutdown(ILogger logger, int count);

    private static string Tag(SnapshotReadOutcome outcome) => outcome switch
    {
        SnapshotReadOutcome.Used => JournalTelemetryTags.Used,
        SnapshotReadOutcome.Missing => JournalTelemetryTags.Missing,
        SnapshotReadOutcome.StateMismatch => JournalTelemetryTags.StateMismatch,
        SnapshotReadOutcome.EventMismatch => JournalTelemetryTags.EventMismatch,
        SnapshotReadOutcome.Unreadable => JournalTelemetryTags.Unreadable,
        SnapshotReadOutcome.Cancelled => JournalTelemetryTags.Cancelled,
        _ => JournalTelemetryTags.Failed,
    };

    private static string Tag(SnapshotWriteReason? reason) => reason switch
    {
        SnapshotWriteReason.Command => JournalTelemetryTags.Command,
        SnapshotWriteReason.Request => JournalTelemetryTags.Request,
        _ => JournalTelemetryTags.Read,
    };

    private static TagList WriteTags(string aggregateType, string reason, string outcome) =>
        new()
        {
            { JournalTelemetryTags.AggregateType, aggregateType },
            { JournalTelemetryTags.SnapshotReason, reason },
            { JournalTelemetryTags.SnapshotWriteOutcome, outcome },
        };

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
