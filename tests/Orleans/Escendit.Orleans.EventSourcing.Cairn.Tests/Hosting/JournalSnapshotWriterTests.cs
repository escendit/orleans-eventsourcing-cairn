// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Hosting;

using System.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using global::Orleans.Runtime;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests <see cref="JournalSnapshotWriter"/>: the silo's bounded queue of background snapshot writes, its writers, and
/// how it drains when the silo stops. The clock is manual.
/// </summary>
public sealed class JournalSnapshotWriterTests : IDisposable
{
    private static readonly JournalStreamId Stream = new("sales.order", "org-01", "order-01");

    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero));
    private readonly TelemetryCapture _capture = new();

    /// <summary>
    /// The writer subscribes once, at <see cref="ServiceLifecycleStage.ApplicationServices"/>: it starts before grains
    /// can activate, and stops after they're deactivated.
    /// </summary>
    [Fact]
    public void GivenASiloLifecycleWhenParticipatingThenSubscribesAtApplicationServices()
    {
        var lifecycle = new RecordingSiloLifecycle();
        using var writer = Writer();

        writer.Participate(lifecycle);

        var subscription = Assert.Single(lifecycle.Subscriptions);
        Assert.Equal(
            (nameof(JournalSnapshotWriter), ServiceLifecycleStage.ApplicationServices),
            (subscription.Name, subscription.Stage));
    }

    /// <summary>
    /// A queued snapshot is written by a writer, and the write completes as answered by the store.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStartedWriterWhenQueuingASnapshotThenItIsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        using var writer = Writer();
        await writer.StartAsync(cancellationToken);

        var queued = writer.Enqueue(store, Stream, Snapshot(1));

        Assert.True(await queued.Completion.WaitAsync(cancellationToken));
        Assert.Equal(1, store.SnapshotOf(Stream)?.Version);
    }

    /// <summary>
    /// A write the store answers without writing, because the event isn't stored, still completes as answered: it's
    /// not tried again.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoEventAtTheVersionWhenQueuingASnapshotThenTheWriteCompletesAsAnswered()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        using var writer = Writer();
        await writer.StartAsync(cancellationToken);

        var queued = writer.Enqueue(store, Stream, Snapshot(1));

        Assert.True(await queued.Completion.WaitAsync(cancellationToken));
        Assert.Null(store.SnapshotOf(Stream));
    }

    /// <summary>
    /// When the queue is full, a write is dropped at once, and logged with the aggregate type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFullQueueWhenQueuingASnapshotThenItIsDroppedAndLogged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        using var writer = Writer(options => options.SnapshotQueueCapacity = 1);

        var first = writer.Enqueue(store, Stream, Snapshot(1));
        var second = writer.Enqueue(store, Stream, Snapshot(1));

        Assert.False(first.IsDone);
        Assert.False(await second.Completion.WaitAsync(cancellationToken));
        var warning = Assert.Single(_capture.Logs, log => log.Level == LogLevel.Warning);
        Assert.Contains("'sales.order'", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A write that fails is logged and completes as not written; the writer goes on with the next one.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFailingWriteWhenQueuingThenItIsLoggedAndTheNextOneIsWritten()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        var failing = new FailingSnapshotStore(store, new TimeoutException("org-01 timed out"));
        using var writer = Writer(options => options.SnapshotWriters = 1);
        await writer.StartAsync(cancellationToken);

        var failed = writer.Enqueue(failing, Stream, Snapshot(1));
        var next = writer.Enqueue(store, Stream, Snapshot(1));

        Assert.False(await failed.Completion.WaitAsync(cancellationToken));
        Assert.True(await next.Completion.WaitAsync(cancellationToken));
        var warning = Assert.Single(_capture.Logs, log => log.Level == LogLevel.Warning);
        Assert.Contains(typeof(TimeoutException).FullName!, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// When the silo stops, the queued writes that run within the drain time are written.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenQueuedWritesWhenStoppingThenTheyAreWrittenWithinTheDrainTime()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        var held = new SignallingSnapshotStore(store);
        held.Hold();
        using var writer = Writer(options => options.SnapshotWriters = 1);
        await writer.StartAsync(cancellationToken);
        var first = writer.Enqueue(held, Stream, Snapshot(1));
        var second = writer.Enqueue(held, Stream, Snapshot(2));

        var stop = writer.StopAsync(cancellationToken);
        held.Release();
        await stop;

        Assert.Equal((true, true), (first.IsWritten, second.IsWritten));
        Assert.DoesNotContain(_capture.Logs, log => log.Level == LogLevel.Warning);
    }

    /// <summary>
    /// When the silo stops and the writes don't finish within the drain time, the running one is cancelled, what's
    /// left is dropped, and the number dropped is logged once.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenWritesThatDontFinishWhenStoppingThenTheyAreDroppedAfterTheDrainTime()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        var held = new SignallingSnapshotStore(store);
        held.Hold();
        using var writer = Writer(options =>
        {
            options.SnapshotWriters = 1;
            options.SnapshotDrainTimeout = TimeSpan.FromSeconds(5);
        });
        await writer.StartAsync(cancellationToken);
        var running = writer.Enqueue(held, Stream, Snapshot(1));
        var queued = writer.Enqueue(held, Stream, Snapshot(2));

        var stop = writer.StopAsync(cancellationToken);
        _time.Advance(await _time.NextTimerAsync(cancellationToken));
        await stop;

        Assert.Equal([TimeSpan.FromSeconds(5)], _time.Scheduled);
        Assert.Equal((true, false, true, false), (running.IsDone, running.IsWritten, queued.IsDone, queued.IsWritten));
        Assert.Null(store.SnapshotOf(Stream));
        var warning = Assert.Single(_capture.Logs, log => log.Level == LogLevel.Warning);
        Assert.Contains("1 background snapshot write(s)", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A write queued after the silo stopped is dropped at once.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStoppedWriterWhenQueuingASnapshotThenItIsDropped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        using var writer = Writer();
        await writer.StartAsync(cancellationToken);
        await writer.StopAsync(cancellationToken);

        var queued = writer.Enqueue(store, Stream, Snapshot(1));

        Assert.False(await queued.Completion.WaitAsync(cancellationToken));
    }

    /// <summary>
    /// A write dropped because the queue is full is counted as dropped, with the aggregate type and the reason only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAFullQueueWhenQueuingASnapshotThenTheDropIsCounted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        using var writer = Writer(options => options.SnapshotQueueCapacity = 1);

        writer.Enqueue(store, Stream, Snapshot(1));
        writer.Enqueue(store, Stream, Snapshot(1));

        var dropped = Assert.Single(_capture.Of("cairn.snapshot.writes"));
        Assert.Equal(1, dropped.Value);
        Assert.Equal(
            new Dictionary<string, object?>
            {
                ["cairn.aggregate.type"] = "sales.order",
                ["cairn.snapshot.reason"] = "read",
                ["cairn.snapshot.write.outcome"] = "dropped",
            },
            dropped.Tags);
    }

    /// <summary>
    /// When the silo stops after the drain time, the write it cancels and each write still queued are counted as
    /// dropped, with their aggregate type; the cancelled one isn't logged as a failure.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenWritesThatDontFinishWhenStoppingThenEachDroppedWriteIsCounted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        var held = new SignallingSnapshotStore(store);
        held.Hold();
        using var writer = Writer(options => options.SnapshotWriters = 1);
        await writer.StartAsync(cancellationToken);
        var running = writer.Enqueue(held, Stream, Snapshot(1));
        writer.Enqueue(held, Stream, Snapshot(2));
        writer.Enqueue(held, Stream, Snapshot(2));

        var stop = writer.StopAsync(cancellationToken);
        _time.Advance(await _time.NextTimerAsync(cancellationToken));
        await stop;

        Assert.False(running.IsWritten);
        var writes = _capture.Of("cairn.snapshot.writes");
        Assert.Equal(3, writes.Count);
        Assert.All(writes, write =>
        {
            Assert.Equal("dropped", write.Tags["cairn.snapshot.write.outcome"]);
            Assert.Equal("sales.order", write.Tags["cairn.aggregate.type"]);
        });
        var warning = Assert.Single(_capture.Logs, log => log.Level == LogLevel.Warning);
        Assert.Contains("2 background snapshot write(s)", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The queue's length is observed when the metrics are collected: the writes queued and not yet taken.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenQueuedWritesWhenTheMetricsAreCollectedThenTheQueueLengthIsReported()
    {
        var store = await StoreWithEventsAsync(TestContext.Current.CancellationToken);
        using var writer = Writer();
        writer.Enqueue(store, Stream, Snapshot(1));
        writer.Enqueue(store, Stream, Snapshot(2));

        _capture.Observe();

        var length = Assert.Single(_capture.Of("cairn.snapshot.queue.length"));
        Assert.Equal(2, length.Value);
        Assert.Empty(length.Tags);
    }

    /// <summary>
    /// A background write is a span of its own, linked to the read that queued it, and not under the silo's start;
    /// it's counted and timed as written, for the read.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAQueuedSnapshotWhenItIsWrittenThenItsSpanIsLinkedToTheReadThatQueuedIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = await StoreWithEventsAsync(cancellationToken);
        using var writer = Writer();
        await writer.StartAsync(cancellationToken);

        var queued = writer.Enqueue(store, Stream, Snapshot(1), _capture.Context);
        Assert.True(await queued.Completion.WaitAsync(cancellationToken));
        await writer.StopAsync(cancellationToken);

        var span = Assert.Single(_capture.Activities);
        Assert.Equal("cairn.snapshot.write", span.OperationName);
        Assert.Null(span.ParentId);
        Assert.NotEqual(_capture.Context.TraceId, span.TraceId);
        Assert.Equal(_capture.Context, Assert.Single(span.Links).Context);
        Assert.Equal("read", span.GetTagItem("cairn.snapshot.reason"));
        Assert.Equal("written", span.GetTagItem("cairn.snapshot.write.outcome"));
        Assert.Equal(
            "written",
            Assert.Single(_capture.Of("cairn.snapshot.writes")).Tags["cairn.snapshot.write.outcome"]);
        Assert.Equal("read", Assert.Single(_capture.Of("cairn.snapshot.write.duration")).Tags["cairn.snapshot.reason"]);
    }

    /// <inheritdoc />
    public void Dispose() => _capture.Dispose();

    private static JournalSnapshot Snapshot(int version) => new(version, 1, "hash", "{}"u8.ToArray());

    private static async Task<InMemoryJournalStore> StoreWithEventsAsync(CancellationToken cancellationToken)
    {
        var store = new InMemoryJournalStore();
        Assert.True(await store.AppendAsync(
            Stream,
            0,
            [Event(1), Event(2)],
            cancellationToken));
        return store;
    }

    private static JournalEvent Event(int number) => new()
    {
        Id = SequentialJournalEventIdGenerator.Id(number),
        Source = "/sales/order-service",
        Type = "com.example.sales.order.line-added.v1",
        DataContentType = "application/json",
        Data = "{}"u8.ToArray(),
        AuthType = "app_user",
        AuthId = "user-01",
        OccurredAt = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
        RaisedAt = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
    };

    private JournalSnapshotWriter Writer(Action<EventJournalOptions>? configure = null)
    {
        var options = new EventJournalOptions { Source = "/sales/order-service" };
        configure?.Invoke(options);
        return new JournalSnapshotWriter(Options.Create(options), _time, _capture.Telemetry);
    }
}
