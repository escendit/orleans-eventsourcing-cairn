// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Diagnostics;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Microsoft.Extensions.Logging;
using Xunit;

/// <summary>
/// Tests the spans, metrics, and logs of an aggregate's appends and reads, and of its snapshot reads and writes.
/// </summary>
public class JournalTelemetryTests
{
    private const string AggregateType = SalesOrderRegistration.AggregateType;

    private const string Organization = "org-telemetry";

    private const string AggregateId = "order-telemetry-0001";

    // A reference only the event's data holds.
    private const string DataReference = "po-telemetry-data";

    private static readonly JournalStreamId Stream = new(AggregateType, Organization, AggregateId);

    private static readonly DateTimeOffset Now = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// An append is a span, tagged with the aggregate type, the number of events, and its outcome.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventsWhenAppendingThenEmitsAnAppendSpanWithTheAggregateTypeAndTheEventCount()
    {
        using var capture = new TelemetryCapture();

        await AppendAsync(capture, new InMemoryJournalStore(), 0, 1, 2);

        var span = Assert.Single(capture.Activities);
        Assert.Equal("cairn.journal.append", span.OperationName);
        Assert.Equal(ActivityKind.Internal, span.Kind);
        Assert.Equal(ActivityStatusCode.Unset, span.Status);
        Assert.Equal(AggregateType, span.GetTagItem("cairn.aggregate.type"));
        Assert.Equal(2, span.GetTagItem("cairn.event.count"));
        Assert.Equal("appended", span.GetTagItem("cairn.append.outcome"));
    }

    /// <summary>
    /// An append is counted, and timed in seconds by the injected clock, with its outcome.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventsWhenAppendingThenCountsTheAppendAndRecordsItsDuration()
    {
        using var capture = new TelemetryCapture();

        await AppendAsync(capture, new InMemoryJournalStore(), 0, 1);

        var append = Assert.Single(capture.Of("cairn.journal.appends"));
        Assert.Equal(1, append.Value);
        AssertTags(append, ("cairn.aggregate.type", AggregateType), ("cairn.append.outcome", "appended"));
        var duration = Assert.Single(capture.Of("cairn.journal.append.duration"));
        Assert.Equal(TelemetryCapture.Step.TotalSeconds, duration.Value);
        AssertTags(duration, ("cairn.aggregate.type", AggregateType), ("cairn.append.outcome", "appended"));
        Assert.Empty(capture.Of("cairn.journal.conflicts"));
    }

    /// <summary>
    /// An append that loses a conflict is counted as a conflict, and its span and log say so.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStaleVersionWhenAppendingThenCountsAConflict()
    {
        var store = new InMemoryJournalStore();
        await AppendAsync(null, store, 0, 1);
        using var capture = new TelemetryCapture();

        var appended = await AppendAsync(capture, store, 0, 2);

        Assert.False(appended);
        var conflict = Assert.Single(capture.Of("cairn.journal.conflicts"));
        Assert.Equal(1, conflict.Value);
        AssertTags(conflict, ("cairn.aggregate.type", AggregateType));
        AssertTags(
            Assert.Single(capture.Of("cairn.journal.appends")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.append.outcome", "conflict"));
        Assert.Equal("conflict", Assert.Single(capture.Activities).GetTagItem("cairn.append.outcome"));
        var log = Assert.Single(capture.Logs);
        Assert.Equal(LogLevel.Information, log.Level);
        Assert.Equal(
            "An append to a 'sales.order' aggregate after version 0 lost a conflict: another writer appended first.",
            log.Message);
    }

    /// <summary>
    /// An append is logged at debug level, with the aggregate type, the number of events, and the version.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenEventsWhenAppendingThenLogsTheAppend()
    {
        using var capture = new TelemetryCapture();

        await AppendAsync(capture, new InMemoryJournalStore(), 0, 1, 2);

        var log = Assert.Single(capture.Logs);
        Assert.Equal(typeof(JournalTelemetry).FullName, log.Category);
        Assert.Equal(LogLevel.Debug, log.Level);
        Assert.Equal("Appended 2 event(s) to a 'sales.order' aggregate after version 0.", log.Message);
    }

    /// <summary>
    /// An append the store fails is an error span, and is timed with the error's type; it's not counted.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoreThatFailsWhenAppendingThenTheSpanIsAnErrorAndTheDurationHasTheErrorType()
    {
        using var capture = new TelemetryCapture();
        var store = new FailingJournalStore(new TimeoutException($"No answer for {AggregateId}."));

        await Assert.ThrowsAsync<TimeoutException>(() => AppendAsync(capture, store, 0, 1));

        var span = Assert.Single(capture.Activities);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Null(span.StatusDescription);
        Assert.Equal(typeof(TimeoutException).FullName, span.GetTagItem("error.type"));
        Assert.Null(span.GetTagItem("cairn.append.outcome"));
        AssertTags(
            Assert.Single(capture.Of("cairn.journal.append.duration")),
            ("cairn.aggregate.type", AggregateType),
            ("error.type", typeof(TimeoutException).FullName));
        Assert.Empty(capture.Of("cairn.journal.appends"));
    }

    /// <summary>
    /// An event that can't be stored fails the command before it reaches the store, so nothing is traced, measured,
    /// or logged.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnEventThatCantBeStoredWhenAppendingThenEmitsNoAppendTelemetry()
    {
        using var capture = new TelemetryCapture();
        var store = new InMemoryJournalStore();
        var journal = Journal(capture);

        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.AppendAsync(
            store,
            [Record(1, organization: "org-other")],
            0,
            TestContext.Current.CancellationToken));

        Assert.Empty(capture.Activities);
        Assert.Empty(capture.Measurements);
        Assert.Empty(capture.Logs);
    }

    /// <summary>
    /// A read records the number of events it read, the replay length, with why the state was read; its span carries
    /// the same.
    /// </summary>
    /// <param name="events">The number of events stored.</param>
    /// <param name="reload">Whether the state is reloaded, rather than loaded by the activation.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public async Task GivenStoredEventsWhenReadingThenRecordsTheReplayLengthAndTheReason(int events, bool reload)
    {
        var store = Seed(events);
        var reason = reload ? "reload" : "activation";
        using var capture = new TelemetryCapture();

        var (version, _) = await ReadAsync(capture, store, reload ? JournalReadReason.Reload : JournalReadReason.Activation);

        Assert.Equal(events, version);
        var replay = Assert.Single(capture.Of("cairn.journal.read.events"));
        Assert.Equal(events, replay.Value);
        AssertTags(
            replay,
            ("cairn.aggregate.type", AggregateType),
            ("cairn.read.reason", reason),
            ("cairn.read.source", "journal"));
        var span = Assert.Single(capture.Activities);
        Assert.Equal("cairn.journal.read", span.OperationName);
        Assert.Equal(AggregateType, span.GetTagItem("cairn.aggregate.type"));
        Assert.Equal(reason, span.GetTagItem("cairn.read.reason"));
        Assert.Equal(events, span.GetTagItem("cairn.event.count"));
        Assert.Equal("journal", span.GetTagItem("cairn.read.source"));
    }

    /// <summary>
    /// The store is called under the append's and the read's spans, so a database client's spans nest under them, and
    /// each span ends before the call returns: the caller's span is current again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnAppendAndAReadWhenTheStoreIsCalledThenItRunsUnderTheirSpans()
    {
        using var capture = new TelemetryCapture();
        var caller = Activity.Current;
        var store = new ObservingJournalStore();

        await AppendAsync(capture, store, 0, 1);
        await ReadAsync(capture, store, JournalReadReason.Activation);

        Assert.Equal(capture.Activities, store.Spans);
        Assert.Equal(["cairn.journal.append", "cairn.journal.read"], store.Spans.Select(span => span!.OperationName));
        Assert.All(store.Spans, span => Assert.Same(caller, span!.Parent));
        Assert.Same(caller, Activity.Current);
    }

    /// <summary>
    /// A read, with its upcasting and folding, is timed in seconds by the injected clock, and logged at debug level.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoredEventsWhenReadingThenRecordsTheReadDurationAndLogsTheRead()
    {
        var store = Seed(2);
        using var capture = new TelemetryCapture();

        await ReadAsync(capture, store, JournalReadReason.Activation);

        var duration = Assert.Single(capture.Of("cairn.journal.read.duration"));
        Assert.Equal(TelemetryCapture.Step.TotalSeconds, duration.Value);
        AssertTags(
            duration,
            ("cairn.aggregate.type", AggregateType),
            ("cairn.read.reason", "activation"),
            ("cairn.read.source", "journal"));
        var log = Assert.Single(capture.Logs);
        Assert.Equal(LogLevel.Debug, log.Level);
        Assert.Equal("Read 2 event(s) of a 'sales.order' aggregate (activation) in 250 ms.", log.Message);
    }

    /// <summary>
    /// A read that fails, here on a gap in the versions, is an error span, and is timed with the error's type; it
    /// records no replay length.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAGapWhenReadingThenTheSpanIsAnErrorAndTheDurationHasTheErrorType()
    {
        var store = new InMemoryJournalStore();
        store.Seed(Stream, new RecordedJournalEvent(2, Journal(null).Prepare(Record(1)), Now));
        using var capture = new TelemetryCapture();

        await Assert.ThrowsAsync<InvalidOperationException>(() => ReadAsync(capture, store, JournalReadReason.Reload));

        var span = Assert.Single(capture.Activities);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(typeof(InvalidOperationException).FullName, span.GetTagItem("error.type"));
        AssertTags(
            Assert.Single(capture.Of("cairn.journal.read.duration")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.read.reason", "reload"),
            ("error.type", typeof(InvalidOperationException).FullName));
        Assert.Empty(capture.Of("cairn.journal.read.events"));
    }

    /// <summary>
    /// No span, metric, or log names the organization or the aggregate, or holds an event's data.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAppendsAConflictAndAReadThenNoTelemetryCarriesTheOrganizationTheAggregateIdOrTheData()
    {
        using var capture = new TelemetryCapture();
        var store = new InMemoryJournalStore();

        await AppendAsync(capture, store, 0, 1);
        await AppendAsync(capture, store, 0, 2);
        await ReadAsync(capture, store, JournalReadReason.Reload);

        string[] secrets = [Organization, AggregateId, DataReference];
        string[] allowed =
            ["cairn.aggregate.type", "cairn.event.count", "cairn.append.outcome", "cairn.read.reason", "cairn.read.source"];
        Assert.Equal(3, capture.Activities.Count);
        Assert.All(capture.Activities, span =>
        {
            Assert.All(span.TagObjects, tag => Assert.Contains(tag.Key, allowed));
            Assert.Empty(span.Events);
            Assert.DoesNotContain(secrets, secret => span.DisplayName.Contains(secret, StringComparison.Ordinal));
        });
        Assert.All(capture.Measurements, measurement =>
        {
            Assert.All(measurement.Tags.Keys, key => Assert.Contains(key, allowed));
            Assert.DoesNotContain(
                measurement.Tags.Values,
                value => secrets.Any(secret => $"{value}".Contains(secret, StringComparison.Ordinal)));
        });
        Assert.Equal(3, capture.Logs.Count);
        Assert.All(capture.Logs, log =>
            Assert.DoesNotContain(secrets, secret => log.Message.Contains(secret, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A read that starts from a usable snapshot says so, and its replay length is the number of events read after the
    /// snapshot. The snapshot's own read is a span under the read's, and is counted and timed as used.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAUsableSnapshotWhenReadingThenTheReadIsFromTheSnapshotAndCountsTheEventsAfterIt()
    {
        var store = Seed(5);
        store.SeedSnapshot(Stream, Snapshot(3), store[Stream][2].Event.Id);
        using var capture = new TelemetryCapture();

        var read = await SnapshotReadAsync(capture, store);

        Assert.Equal((5, 3), (read.Version, read.SnapshotVersion));
        var replay = Assert.Single(capture.Of("cairn.journal.read.events"));
        Assert.Equal(2, replay.Value);
        AssertTags(
            replay,
            ("cairn.aggregate.type", AggregateType),
            ("cairn.read.reason", "activation"),
            ("cairn.read.source", "snapshot"));
        var (readSpan, snapshotSpan) = ReadSpans(capture);
        Assert.Equal("snapshot", readSpan.GetTagItem("cairn.read.source"));
        Assert.Equal(2, readSpan.GetTagItem("cairn.event.count"));
        Assert.Equal(readSpan.SpanId, snapshotSpan.ParentSpanId);
        Assert.Equal(AggregateType, snapshotSpan.GetTagItem("cairn.aggregate.type"));
        Assert.Equal("used", snapshotSpan.GetTagItem("cairn.snapshot.read.outcome"));
        Assert.Equal(ActivityStatusCode.Unset, snapshotSpan.Status);
        var counted = Assert.Single(capture.Of("cairn.snapshot.reads"));
        Assert.Equal(1, counted.Value);
        AssertTags(counted, ("cairn.aggregate.type", AggregateType), ("cairn.snapshot.read.outcome", "used"));
        var duration = Assert.Single(capture.Of("cairn.snapshot.read.duration"));
        Assert.Equal(TelemetryCapture.Step.TotalSeconds, duration.Value);
        AssertTags(duration, ("cairn.aggregate.type", AggregateType), ("cairn.snapshot.read.outcome", "used"));
    }

    /// <summary>
    /// A snapshot that's ignored is counted, once, by why: there's none, it's of another state, its event isn't
    /// stored, or its data isn't a state. The read is from the journal, and its replay length is every event.
    /// </summary>
    /// <param name="outcome">Why the snapshot is ignored, as the outcome reports it.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("missing")]
    [InlineData("state_mismatch")]
    [InlineData("event_mismatch")]
    [InlineData("unreadable")]
    public async Task GivenNoUsableSnapshotWhenReadingThenCountsTheSnapshotReadByWhyItIsIgnored(string outcome)
    {
        var store = Seed(3);
        switch (outcome)
        {
            case "state_mismatch":
                store.SeedSnapshot(Stream, Snapshot(2) with { StateHash = "another" }, store[Stream][1].Event.Id);
                break;
            case "event_mismatch":
                store.SeedSnapshot(Stream, Snapshot(2), SequentialJournalEventIdGenerator.Id(99));
                break;
            case "unreadable":
                store.SeedSnapshot(
                    Stream,
                    Snapshot(2) with { Data = Encoding.UTF8.GetBytes("null") },
                    store[Stream][1].Event.Id);
                break;
            default:
                break;
        }

        using var capture = new TelemetryCapture();

        var read = await SnapshotReadAsync(capture, store);

        Assert.Equal((3, 0), (read.Version, read.SnapshotVersion));
        var counted = Assert.Single(capture.Of("cairn.snapshot.reads"));
        AssertTags(counted, ("cairn.aggregate.type", AggregateType), ("cairn.snapshot.read.outcome", outcome));
        var replay = Assert.Single(capture.Of("cairn.journal.read.events"));
        Assert.Equal(3, replay.Value);
        Assert.Equal("journal", replay.Tags["cairn.read.source"]);
        var (readSpan, snapshotSpan) = ReadSpans(capture);
        Assert.Equal("journal", readSpan.GetTagItem("cairn.read.source"));
        Assert.Equal(outcome, snapshotSpan.GetTagItem("cairn.snapshot.read.outcome"));
        Assert.Equal(ActivityStatusCode.Unset, snapshotSpan.Status);
    }

    /// <summary>
    /// A snapshot whose data doesn't deserialize is counted as unreadable, with the error's type, and isn't an error
    /// span: the journal answers the read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotDataThatDoesntDeserializeWhenReadingThenCountsItAsUnreadableWithTheErrorType()
    {
        var store = Seed(2);
        store.SeedSnapshot(Stream, Snapshot(2) with { Data = Encoding.UTF8.GetBytes("[]") }, store[Stream][1].Event.Id);
        using var capture = new TelemetryCapture();

        await SnapshotReadAsync(capture, store);

        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.reads")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.read.outcome", "unreadable"),
            ("error.type", typeof(JsonException).FullName));
        var (_, snapshotSpan) = ReadSpans(capture);
        Assert.Equal(ActivityStatusCode.Unset, snapshotSpan.Status);
        Assert.Equal(typeof(JsonException).FullName, snapshotSpan.GetTagItem("error.type"));
    }

    /// <summary>
    /// A snapshot read that fails is an error span, counted as failed with the error's type, and the read goes on
    /// from the journal.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenASnapshotReadThatFailsWhenReadingThenItIsAnErrorSpanAndCountedAsFailed()
    {
        var store = Seed(2);
        var failing = new FailingSnapshotStore(store, new TimeoutException($"No answer for {AggregateId}."));
        using var capture = new TelemetryCapture();

        var read = await SnapshotJournal(capture).ReadAsync(
            store,
            failing,
            (state, envelope) => state.Apply(envelope.Data),
            JournalReadReason.Activation,
            TestContext.Current.CancellationToken);

        Assert.Equal((2, 0), (read.Version, read.SnapshotVersion));
        var (readSpan, snapshotSpan) = ReadSpans(capture);
        Assert.Equal(ActivityStatusCode.Error, snapshotSpan.Status);
        Assert.Null(snapshotSpan.StatusDescription);
        Assert.Equal("failed", snapshotSpan.GetTagItem("cairn.snapshot.read.outcome"));
        Assert.Equal(typeof(TimeoutException).FullName, snapshotSpan.GetTagItem("error.type"));
        Assert.Equal(ActivityStatusCode.Unset, readSpan.Status);
        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.reads")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.read.outcome", "failed"),
            ("error.type", typeof(TimeoutException).FullName));
    }

    /// <summary>
    /// A snapshot read that the read's cancellation stops is an error span, counted as cancelled with the error's
    /// type, and never logged; the read is cancelled with it.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenACancelledReadWhenReadingTheSnapshotThenItIsAnErrorSpanAndCountedAsCancelled()
    {
        var store = Seed(2);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var cancelled = new FailingSnapshotStore(store, new OperationCanceledException(cancellation.Token));
        using var capture = new TelemetryCapture();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SnapshotJournal(capture).ReadAsync(
            store,
            cancelled,
            (state, envelope) => state.Apply(envelope.Data),
            JournalReadReason.Activation,
            cancellation.Token));

        var (readSpan, snapshotSpan) = ReadSpans(capture);
        Assert.Equal(ActivityStatusCode.Error, snapshotSpan.Status);
        Assert.Null(snapshotSpan.StatusDescription);
        Assert.Equal("cancelled", snapshotSpan.GetTagItem("cairn.snapshot.read.outcome"));
        Assert.Equal(typeof(OperationCanceledException).FullName, snapshotSpan.GetTagItem("error.type"));
        Assert.Equal(ActivityStatusCode.Error, readSpan.Status);
        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.reads")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.read.outcome", "cancelled"),
            ("error.type", typeof(OperationCanceledException).FullName));
        Assert.Single(capture.Of("cairn.snapshot.read.duration"));
        Assert.DoesNotContain(capture.Logs, log => log.Level >= LogLevel.Warning);
    }

    /// <summary>
    /// A snapshot written after a command, or on the grain's request, is a span under the caller's, and is counted
    /// and timed with its reason.
    /// </summary>
    /// <param name="expected">The reason, as it's reported: <c>command</c> or <c>request</c>.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("command")]
    [InlineData("request")]
    public async Task GivenASnapshotWhenWritingThenTracesCountsAndTimesTheWriteWithItsReason(string expected)
    {
        var reason = expected == "request" ? SnapshotWriteReason.Request : SnapshotWriteReason.Command;
        var store = Seed(2);
        using var capture = new TelemetryCapture();
        var caller = Activity.Current;

        var written = await SnapshotJournal(capture).WriteSnapshotAsync(
            store,
            new SalesOrderState { Placed = true },
            2,
            reason,
            TestContext.Current.CancellationToken);

        Assert.True(written);
        var span = Assert.Single(capture.Activities);
        Assert.Equal("cairn.snapshot.write", span.OperationName);
        Assert.Same(caller, span.Parent);
        Assert.Equal(AggregateType, span.GetTagItem("cairn.aggregate.type"));
        Assert.Equal(expected, span.GetTagItem("cairn.snapshot.reason"));
        Assert.Equal("written", span.GetTagItem("cairn.snapshot.write.outcome"));
        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.writes")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.reason", expected),
            ("cairn.snapshot.write.outcome", "written"));
        var duration = Assert.Single(capture.Of("cairn.snapshot.write.duration"));
        Assert.Equal(TelemetryCapture.Step.TotalSeconds, duration.Value);
        AssertTags(duration, ("cairn.aggregate.type", AggregateType), ("cairn.snapshot.reason", expected));
    }

    /// <summary>
    /// A snapshot write the store fails is an error span, counted as failed and timed with the error's type, and
    /// logged as a warning.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoreThatFailsWhenWritingASnapshotThenItIsAnErrorSpanAndCountedAsFailed()
    {
        var store = Seed(2);
        var failing = new FailingSnapshotStore(store, new TimeoutException($"No answer for {AggregateId}."));
        using var capture = new TelemetryCapture();

        var written = await SnapshotJournal(capture).WriteSnapshotAsync(
            failing,
            new SalesOrderState { Placed = true },
            2,
            SnapshotWriteReason.Command,
            TestContext.Current.CancellationToken);

        Assert.False(written);
        var span = Assert.Single(capture.Activities);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Null(span.StatusDescription);
        Assert.Equal("failed", span.GetTagItem("cairn.snapshot.write.outcome"));
        Assert.Equal(typeof(TimeoutException).FullName, span.GetTagItem("error.type"));
        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.writes")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.reason", "command"),
            ("cairn.snapshot.write.outcome", "failed"),
            ("error.type", typeof(TimeoutException).FullName));
        AssertTags(
            Assert.Single(capture.Of("cairn.snapshot.write.duration")),
            ("cairn.aggregate.type", AggregateType),
            ("cairn.snapshot.reason", "command"),
            ("error.type", typeof(TimeoutException).FullName));
        Assert.Equal(LogLevel.Warning, Assert.Single(capture.Logs).Level);
    }

    /// <summary>
    /// No span or metric of a snapshot read or write names the organization or the aggregate, or holds the state.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenSnapshotReadsAndWritesThenNoTelemetryCarriesTheOrganizationTheAggregateIdOrTheState()
    {
        var store = Seed(3);
        store.SeedSnapshot(Stream, Snapshot(2), store[Stream][1].Event.Id);
        var failing = new FailingSnapshotStore(store, new TimeoutException($"No answer for {AggregateId}."));
        using var capture = new TelemetryCapture();
        var journal = SnapshotJournal(capture);
        var cancellationToken = TestContext.Current.CancellationToken;

        var read = await SnapshotReadAsync(capture, store);
        await journal.ReadAsync(store, failing, (state, envelope) => state.Apply(envelope.Data), JournalReadReason.Reload, cancellationToken);
        await journal.WriteSnapshotAsync(store, read.State, 3, SnapshotWriteReason.Command, cancellationToken);
        await journal.WriteSnapshotAsync(failing, read.State, 3, SnapshotWriteReason.Request, cancellationToken);

        Assert.Equal(6, capture.Activities.Count);
        AssertCarriesNoSecrets(
            capture,
            "cairn.aggregate.type",
            "cairn.event.count",
            "cairn.read.reason",
            "cairn.read.source",
            "cairn.snapshot.read.outcome",
            "cairn.snapshot.write.outcome",
            "cairn.snapshot.reason",
            "error.type");
    }

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> Journal(TelemetryCapture? capture) =>
        new(
            Stream,
            SalesOrderRegistrations.Registry(),
            "/sales/order-service",
            capture?.Telemetry ?? DiscardedTelemetry.Instance);

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> SnapshotJournal(TelemetryCapture capture)
    {
        var registration = SalesOrderRegistrations.Build(
            aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 10));
        return new(
            Stream,
            EventRegistry.Create(AggregateType, registration),
            "/sales/order-service",
            capture.Telemetry,
            SnapshotSettings.Create(registration.Snapshots!));
    }

    // The state the seeded events fold into at a version: an order placed, then a line of quantity 1 per event.
    private static JournalSnapshot Snapshot(int version)
    {
        var state = new SalesOrderState();
        state.Apply(new OrderPlaced(120.50m, "EUR", DataReference));
        for (var line = 2; line <= version; line++)
        {
            state.Apply(new OrderLineAdded("sku-1", line));
        }

        return new JournalSnapshot(
            version,
            1,
            StateContractHash.Compute(SalesOrderJson.Default.SalesOrderState),
            JsonSerializer.SerializeToUtf8Bytes(state, SalesOrderJson.Default.SalesOrderState));
    }

    private static Task<AggregateRead<SalesOrderState>> SnapshotReadAsync(TelemetryCapture capture, InMemoryJournalStore store) =>
        SnapshotJournal(capture).ReadAsync(
            store,
            store,
            (state, envelope) => state.Apply(envelope.Data),
            JournalReadReason.Activation,
            TestContext.Current.CancellationToken);

    // The read's span and its snapshot read's, which ends first.
    private static (Activity Read, Activity Snapshot) ReadSpans(TelemetryCapture capture)
    {
        Assert.Equal(2, capture.Activities.Count);
        return (
            Assert.Single(capture.Activities, span => span.OperationName == "cairn.journal.read"),
            Assert.Single(capture.Activities, span => span.OperationName == "cairn.snapshot.read"));
    }

    private static IJournalEnvelope<SalesOrderEvent> Record(int id, string organization = Organization) =>
        new JournalEnvelope<SalesOrderEvent>
        {
            Data = id == 1 ? new OrderPlaced(120.50m, "EUR", DataReference) : new OrderLineAdded("sku-1", id),
            Id = SequentialJournalEventIdGenerator.Id(id),
            Organization = organization,
            OccurredAt = Now,
            RaisedAt = Now,
            AuthType = "app_user",
            AuthId = "user-01",
        };

    private static Task<bool> AppendAsync(
        TelemetryCapture? capture,
        IJournalStore store,
        int expectedVersion,
        params int[] ids) =>
        Journal(capture).AppendAsync(
            store,
            [.. ids.Select(id => Record(id))],
            expectedVersion,
            TestContext.Current.CancellationToken);

    private static Task<KeyValuePair<int, SalesOrderState>> ReadAsync(
        TelemetryCapture capture,
        IJournalStore store,
        JournalReadReason reason) =>
        Journal(capture).ReadAsync(
            store,
            (state, envelope) => state.Apply(envelope.Data),
            reason,
            TestContext.Current.CancellationToken);

    private static InMemoryJournalStore Seed(int events)
    {
        var store = new InMemoryJournalStore();
        var journal = Journal(null);
        for (var version = 1; version <= events; version++)
        {
            store.Seed(Stream, new RecordedJournalEvent(version, journal.Prepare(Record(version)), Now));
        }

        return store;
    }

    // Every span, metric, and log carries only the allowed tags, and never the organization, the aggregate id, or data.
    private static void AssertCarriesNoSecrets(TelemetryCapture capture, params string[] allowed)
    {
        string[] secrets = [Organization, AggregateId, DataReference];
        Assert.All(capture.Activities, span =>
        {
            Assert.All(span.TagObjects, tag => Assert.Contains(tag.Key, allowed));
            Assert.Empty(span.Events);
            Assert.Null(span.StatusDescription);
            Assert.DoesNotContain(secrets, secret => span.DisplayName.Contains(secret, StringComparison.Ordinal));
        });
        Assert.All(capture.Measurements, measurement =>
        {
            Assert.All(measurement.Tags.Keys, key => Assert.Contains(key, allowed));
            Assert.DoesNotContain(
                measurement.Tags.Values,
                value => secrets.Any(secret => $"{value}".Contains(secret, StringComparison.Ordinal)));
        });
        Assert.All(capture.Logs, log =>
            Assert.DoesNotContain(secrets, secret => log.Message.Contains(secret, StringComparison.Ordinal)));
    }

    private static void AssertTags(CapturedMeasurement measurement, params (string Key, object? Value)[] expected) =>
        Assert.Equal(
            expected.OrderBy(tag => tag.Key, StringComparer.Ordinal),
            measurement.Tags.Select(tag => (tag.Key, tag.Value)).OrderBy(tag => tag.Key, StringComparer.Ordinal));
}
