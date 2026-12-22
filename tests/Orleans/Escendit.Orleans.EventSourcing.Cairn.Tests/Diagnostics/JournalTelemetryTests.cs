// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Diagnostics;

using System.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Microsoft.Extensions.Logging;
using Xunit;

/// <summary>
/// Tests the spans, metrics, and logs of an aggregate's appends and reads.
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
        AssertTags(replay, ("cairn.aggregate.type", AggregateType), ("cairn.read.reason", reason));
        var span = Assert.Single(capture.Activities);
        Assert.Equal("cairn.journal.read", span.OperationName);
        Assert.Equal(AggregateType, span.GetTagItem("cairn.aggregate.type"));
        Assert.Equal(reason, span.GetTagItem("cairn.read.reason"));
        Assert.Equal(events, span.GetTagItem("cairn.event.count"));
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
        AssertTags(duration, ("cairn.aggregate.type", AggregateType), ("cairn.read.reason", "activation"));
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
        string[] allowed = ["cairn.aggregate.type", "cairn.event.count", "cairn.append.outcome", "cairn.read.reason"];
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

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> Journal(TelemetryCapture? capture) =>
        new(
            Stream,
            SalesOrderRegistrations.Registry(),
            "/sales/order-service",
            capture?.Telemetry ?? DiscardedTelemetry.Instance);

    private static Recorded<SalesOrderEvent> Record(int id, string organization = Organization) =>
        new()
        {
            Event = id == 1 ? new OrderPlaced(120.50m, "EUR", DataReference) : new OrderLineAdded("sku-1", id),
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
            (state, @event) => state.Apply(@event),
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

    private static void AssertTags(CapturedMeasurement measurement, params (string Key, object? Value)[] expected) =>
        Assert.Equal(
            expected.OrderBy(tag => tag.Key, StringComparer.Ordinal),
            measurement.Tags.Select(tag => (tag.Key, tag.Value)).OrderBy(tag => tag.Key, StringComparer.Ordinal));
}
