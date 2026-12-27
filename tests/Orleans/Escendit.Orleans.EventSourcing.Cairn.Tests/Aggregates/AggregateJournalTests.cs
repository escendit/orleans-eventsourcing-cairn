// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using System.Text;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Diagnostics;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Hosting;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fixtures;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Xunit;

/// <summary>
/// Tests how an aggregate's raised events are written to the journal, and how its stored events are read, upcast,
/// and folded.
/// </summary>
public class AggregateJournalTests
{
    private const string Source = "/sales/order-service";

    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    private static readonly JournalStreamId Stream = new(SalesOrderRegistration.AggregateType, "org-01", "order-0001");

    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private static readonly Guid Correlation = Guid.Parse("01940000-0000-7000-9000-000000000001");

    /// <summary>
    /// A raised event is written with its metadata, the silo's source, and its registered type and dataschema; its
    /// data is its source-generated JSON.
    /// </summary>
    [Fact]
    public void GivenARaisedEventWhenPreparingThenItIsWrittenAsStored()
    {
        var placed = new OrderPlaced(120.50m, "EUR", "po-01");

        var @event = Journal().Prepare(Record(placed));

        Assert.Equal(SequentialJournalEventIdGenerator.Id(1), @event.Id);
        Assert.Equal(Source, @event.Source);
        Assert.Equal(SalesOrderRegistration.PlacedType, @event.Type);
        Assert.Equal(SalesOrderRegistration.PlacedSchema, @event.DataSchema);
        Assert.Equal("application/json", @event.DataContentType);
        Assert.Equal(
            """{"amount":120.50,"currency":"EUR","reference":"po-01"}""",
            Encoding.UTF8.GetString(@event.Data!.Value.Span));
        Assert.Equal((Now, Now), (@event.OccurredAt, @event.RaisedAt));
        Assert.Equal(("app_user", "user-01"), (@event.AuthType, @event.AuthId));
        Assert.Equal((Correlation, (Guid?)null), (@event.CorrelationId, @event.CausationId));
        Assert.Equal((TraceParent, (string?)null), (@event.TraceParent, @event.TraceState));
        Assert.Null(@event.PartitionKey);
        Assert.Null(@event.DataRef);
    }

    /// <summary>
    /// An event recorded for another organization than the aggregate's is rejected.
    /// </summary>
    [Fact]
    public void GivenAnEventOfAnotherOrganizationWhenPreparingThenThrows()
    {
        var recorded = Record(new OrderPlaced(1m, "EUR"), organization: "org-02");

        var exception = Assert.Throws<InvalidOperationException>(() => Journal().Prepare(recorded));

        Assert.Contains("'org-02'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event whose type isn't registered is rejected.
    /// </summary>
    [Fact]
    public void GivenAnUnregisteredEventWhenPreparingThenThrows()
    {
        var journal = Journal(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema));

        var exception = Assert.Throws<InvalidOperationException>(
            () => journal.Prepare(Record(new OrderLineAdded("sku-1", 1))));

        Assert.Contains(typeof(OrderLineAdded).ToString(), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Metadata the journal store would reject is rejected when the event is raised, naming the attribute.
    /// </summary>
    [Fact]
    public void GivenUnstorableMetadataWhenPreparingThenThrowsNamingTheAttribute()
    {
        var recorded = Record(new OrderPlaced(1m, "EUR"), authType: "app user");

        var exception = Assert.Throws<InvalidOperationException>(() => Journal().Prepare(recorded));

        Assert.Contains(nameof(JournalEvent.AuthType), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Events are appended after the aggregate's version, written once: a prepared event is appended as it was
    /// prepared.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenPreparedEventsWhenAppendingThenTheyAreStoredAsPrepared()
    {
        var store = new InMemoryJournalStore();
        var journal = Journal();
        var placed = Record(new OrderPlaced(1m, "EUR"));
        var prepared = journal.Prepare(placed);
        var line = Record(new OrderLineAdded("sku-1", 2), id: 2);

        var appended = await journal.AppendAsync(store, [placed, line], 0, TestContext.Current.CancellationToken);

        Assert.True(appended);
        Assert.Collection(
            store[Stream],
            first => Assert.Same(prepared, first.Event),
            second => Assert.Equal(SalesOrderRegistration.LineAddedType, second.Event.Type));
    }

    /// <summary>
    /// A conflict is passed on as <see langword="false"/>, and nothing is stored.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAStaleVersionWhenAppendingThenReturnsFalse()
    {
        var store = new InMemoryJournalStore();
        var journal = Journal();
        await journal.AppendAsync(store, [Record(new OrderPlaced(1m, "EUR"))], 0, TestContext.Current.CancellationToken);

        var appended = await journal.AppendAsync(
            store,
            [Record(new OrderLineAdded("sku-1", 2), id: 2)],
            0,
            TestContext.Current.CancellationToken);

        Assert.False(appended);
        Assert.Single(store[Stream]);
    }

    /// <summary>
    /// An event of another organization is never appended.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAnEventOfAnotherOrganizationWhenAppendingThenThrowsAndStoresNothing()
    {
        var store = new InMemoryJournalStore();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Journal().AppendAsync(
            store,
            [Record(new OrderPlaced(1m, "EUR"), organization: "org-02")],
            0,
            TestContext.Current.CancellationToken));

        Assert.Empty(store.Appends);
    }

    /// <summary>
    /// An event raised with a source of its own is written with it, in place of the silo's.
    /// </summary>
    [Fact]
    public void GivenARaisedEventWithASourceWhenPreparingThenItIsWrittenWithIt()
    {
        var @event = Journal().Prepare(Record(new OrderPlaced(1m, "EUR"), source: "/sales/import"));

        Assert.Equal("/sales/import", @event.Source);
    }

    /// <summary>
    /// The stored events are read, upcast, and folded in version order: a v1 <c>placed</c> becomes the current shape.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoredFixturesWhenReadingThenFoldsThemUpcastIntoTheState()
    {
        var store = new InMemoryJournalStore();
        foreach (var fixture in EventFixture.LoadAll(SalesOrderRegistration.AggregateType).Where(IsOfStream))
        {
            store.Seed(fixture.Stream, fixture.Recorded);
        }

        var (version, state) = await Journal().ReadAsync(store, Apply, JournalReadReason.Activation, TestContext.Current.CancellationToken);

        Assert.Equal(2, version);
        Assert.True(state.Placed);
        Assert.Equal((120.50m, SalesOrderUpcasters.DefaultCurrency, 3), (state.Amount, state.Currency, state.Quantity));
    }

    /// <summary>
    /// Each stored event is folded in an envelope of its exact current type, upcast or not, with the metadata stored
    /// with it, and the stream's organization.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenStoredFixturesWhenReadingThenEachEventComesInAnEnvelopeWithItsStoredMetadata()
    {
        var store = new InMemoryJournalStore();
        var fixtures = EventFixture.LoadAll(SalesOrderRegistration.AggregateType).Where(IsOfStream).ToList();
        foreach (var fixture in fixtures)
        {
            store.Seed(fixture.Stream, fixture.Recorded);
        }

        List<IJournalEnvelope<SalesOrderEvent>> envelopes = [];
        await Journal().ReadAsync(
            store,
            (state, envelope) => envelopes.Add(envelope),
            JournalReadReason.Activation,
            TestContext.Current.CancellationToken);

        Assert.Collection(
            envelopes,
            placed => Assert.IsType<JournalEnvelope<OrderPlaced>>(placed),
            line => Assert.IsType<JournalEnvelope<OrderLineAdded>>(line));
        Assert.All(fixtures.Zip(envelopes), pair =>
        {
            var (stored, envelope) = (pair.First.Recorded.Event, pair.Second);
            Assert.Equal(
                (stored.Id, Stream.Organization, stored.Source, stored.OccurredAt, stored.RaisedAt),
                (envelope.Id, envelope.Organization, envelope.Source!, envelope.OccurredAt, envelope.RaisedAt));
            Assert.Equal(
                (stored.AuthType, stored.AuthId, stored.CorrelationId, stored.CausationId),
                (envelope.AuthType, envelope.AuthId, envelope.CorrelationId, envelope.CausationId));
            Assert.Equal((stored.TraceParent, stored.TraceState), (envelope.TraceParent, envelope.TraceState));
        });
    }

    /// <summary>
    /// An aggregate with no events is at version 0, in its initial state.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoStoredEventsWhenReadingThenReturnsTheInitialState()
    {
        var (version, state) = await Journal().ReadAsync(
            new InMemoryJournalStore(),
            Apply,
            JournalReadReason.Activation,
            TestContext.Current.CancellationToken);

        Assert.Equal(0, version);
        Assert.False(state.Placed);
    }

    /// <summary>
    /// A stream with a gap in its versions isn't folded: the state would be wrong.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAGapInTheVersionsWhenReadingThenThrows()
    {
        var store = new InMemoryJournalStore();
        var line = EventFixture.Load(SalesOrderRegistration.AggregateType, "com.example.sales.order.line-added.v1.0.json");
        store.Seed(line.Stream, line.Recorded);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Journal().ReadAsync(store, Apply, JournalReadReason.Activation, TestContext.Current.CancellationToken));

        Assert.Contains("version 2", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A usable snapshot is the state the read starts from: only the events after its version are read and folded,
    /// and the version is the snapshot's plus theirs.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAUsableSnapshotWhenReadingThenFoldsOnlyTheEventsAfterIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 4, cancellationToken);
        var snapshotted = new SalesOrderState { Placed = true, Amount = 80.00m, Currency = "CHF", Quantity = 100 };
        store.SeedSnapshot(Stream, Snapshot(3, snapshotted), store[Stream][2].Event.Id);
        using var capture = new TelemetryCapture();

        var read = await SnapshotJournal(capture.Telemetry).ReadAsync(
            store,
            store,
            Apply,
            JournalReadReason.Activation,
            cancellationToken);

        Assert.Equal((5, 3), (read.Version, read.SnapshotVersion));
        Assert.Equal(102, read.State.Quantity);
        Assert.Equal([(Stream, 3)], store.ReadsAfter);
        Assert.Equal(2, Assert.Single(capture.Of("cairn.journal.read.events")).Value);
    }

    /// <summary>
    /// Without a snapshot, or with one of another state, or at an event that isn't stored, the stream is read from
    /// its first event, and the read says it started from none.
    /// </summary>
    /// <param name="status">Why the snapshot can't be used.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData(JournalSnapshotStatus.Missing)]
    [InlineData(JournalSnapshotStatus.StateMismatch)]
    [InlineData(JournalSnapshotStatus.EventMismatch)]
    public async Task GivenNoUsableSnapshotWhenReadingThenReplaysTheWholeStream(JournalSnapshotStatus status)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 2, cancellationToken);
        var wrong = new SalesOrderState { Placed = true, Quantity = 100 };
        switch (status)
        {
            case JournalSnapshotStatus.StateMismatch:
                store.SeedSnapshot(Stream, Snapshot(2, wrong) with { StateHash = "another" }, store[Stream][1].Event.Id);
                break;
            case JournalSnapshotStatus.EventMismatch:
                store.SeedSnapshot(Stream, Snapshot(2, wrong), SequentialJournalEventIdGenerator.Id(99));
                break;
            default:
                break;
        }

        var read = await SnapshotJournal().ReadAsync(store, store, Apply, JournalReadReason.Activation, cancellationToken);

        Assert.Equal((3, 0, 2), (read.Version, read.SnapshotVersion, read.State.Quantity));
    }

    /// <summary>
    /// A snapshot whose data isn't a state of the build is never applied: the stream is read from its first event,
    /// with a warning that names the aggregate type only.
    /// </summary>
    /// <param name="data">The snapshot's data.</param>
    /// <returns>A task that completes when the test has run.</returns>
    [Theory]
    [InlineData("{\"placed\":\"yes\"}")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    public async Task GivenAnUnreadableSnapshotWhenReadingThenReplaysTheWholeStreamAndWarns(string data)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        store.SeedSnapshot(
            Stream,
            Snapshot(2, new SalesOrderState()) with { Data = Encoding.UTF8.GetBytes(data) },
            store[Stream][1].Event.Id);
        using var capture = new TelemetryCapture();

        var read = await SnapshotJournal(capture.Telemetry).ReadAsync(
            store,
            store,
            Apply,
            JournalReadReason.Activation,
            cancellationToken);

        Assert.Equal((2, 0, 1), (read.Version, read.SnapshotVersion, read.State.Quantity));
        var warning = Assert.Single(capture.Logs, log => log.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains("'sales.order'", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A snapshot read that fails is answered by the journal alone: the stream is read from its first event, with a
    /// warning that names the aggregate type and the error's type, never its message.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenTheSnapshotReadFailsWhenReadingThenReplaysTheWholeStreamAndWarns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        var snapshots = new FailingSnapshotStore(store, new TimeoutException("org-01/order-0001 timed out"));
        using var capture = new TelemetryCapture();

        var read = await SnapshotJournal(capture.Telemetry).ReadAsync(
            store,
            snapshots,
            Apply,
            JournalReadReason.Activation,
            cancellationToken);

        Assert.Equal((2, 0), (read.Version, read.SnapshotVersion));
        var warning = Assert.Single(capture.Logs, log => log.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains(typeof(TimeoutException).FullName!, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A gap in the versions after the snapshot isn't folded either: the read fails, as without a snapshot.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAGapAfterTheSnapshotWhenReadingThenThrows()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        var line = store[Stream][1];
        store.Seed(Stream, line with { Version = 4, Event = line.Event with { Id = SequentialJournalEventIdGenerator.Id(50) } });
        store.SeedSnapshot(Stream, Snapshot(2, new SalesOrderState { Placed = true }), line.Event.Id);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => SnapshotJournal().ReadAsync(
            store,
            store,
            Apply,
            JournalReadReason.Activation,
            cancellationToken));

        Assert.Contains("version 4 after version 2", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without snapshots registered, the snapshot store isn't asked, and the read is the whole stream.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenNoSnapshotsRegisteredWhenReadingThenTheSnapshotStoreIsNotAsked()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        store.SeedSnapshot(Stream, Snapshot(2, new SalesOrderState { Quantity = 100 }), store[Stream][1].Event.Id);

        var read = await Journal().ReadAsync(store, store, Apply, JournalReadReason.Activation, cancellationToken);

        Assert.Equal((2, 0, 1), (read.Version, read.SnapshotVersion, read.State.Quantity));
        Assert.Empty(store.ReadsAfter);
    }

    /// <summary>
    /// A snapshot is the state's JSON at a version, with the build's state version and state hash.
    /// </summary>
    [Fact]
    public void GivenAStateWhenCreatingASnapshotThenItIsTheStatesJsonWithTheBuildsStateVersionAndHash()
    {
        var journal = SnapshotJournal();
        var state = new SalesOrderState { Placed = true, Amount = 80.00m, Currency = "CHF", Quantity = 2 };

        var snapshot = journal.CreateSnapshot(state, 3);

        Assert.Equal(Snapshot(3, state) with { Data = snapshot.Data }, snapshot);
        Assert.Equal(
            """{"placed":true,"amount":80.00,"currency":"CHF","quantity":2}""",
            Encoding.UTF8.GetString(snapshot.Data.Span));
    }

    /// <summary>
    /// A snapshot that a custom converter in the state can't read, with an exception System.Text.Json doesn't wrap,
    /// is never applied either: the stream is read from its first event, with a warning that names the aggregate type
    /// and the error's type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAConverterThatThrowsOnReadWhenReadingThenReplaysTheWholeStreamAndWarns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        store.SeedSnapshot(Stream, Snapshot(2, new SalesOrderState { Quantity = 100 }), store[Stream][1].Event.Id);
        using var capture = new TelemetryCapture();

        var read = await ConverterJournal(capture.Telemetry, failsOnRead: true).ReadAsync(
            store,
            store,
            Apply,
            JournalReadReason.Activation,
            cancellationToken);

        Assert.Equal((2, 0, 1), (read.Version, read.SnapshotVersion, read.State.Quantity));
        var warning = Assert.Single(capture.Logs, log => log.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains("'sales.order'", warning.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(FormatException).FullName!, warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A state that a custom converter can't write, with an exception System.Text.Json doesn't wrap, is never written
    /// and never thrown: the write answers that it failed, with a warning that names the aggregate type only.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task GivenAConverterThatThrowsOnWriteWhenWritingASnapshotThenNothingIsWrittenAndItWarns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new InMemoryJournalStore();
        await SeedAsync(store, lines: 1, cancellationToken);
        using var capture = new TelemetryCapture();

        var written = await ConverterJournal(capture.Telemetry, failsOnRead: false).WriteSnapshotAsync(
            store,
            new SalesOrderState { Placed = true, Quantity = 1 },
            2,
            SnapshotWriteReason.Command,
            cancellationToken);

        Assert.False(written);
        Assert.Empty(store.SnapshotWrites);
        var warning = Assert.Single(capture.Logs, log => log.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        Assert.Contains("'sales.order'", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org-01", warning.Message, StringComparison.Ordinal);
        AssertSerializationFailureCounted(capture, "command");
    }

    /// <summary>
    /// A state that a custom converter can't write is never queued for the background either, and never thrown.
    /// </summary>
    [Fact]
    public void GivenAConverterThatThrowsOnWriteWhenQueuingASnapshotThenNothingIsQueued()
    {
        var store = new InMemoryJournalStore();
        using var capture = new TelemetryCapture();
        using var writer = new JournalSnapshotWriter(
            Microsoft.Extensions.Options.Options.Create(new EventJournalOptions()),
            new ManualTimeProvider(new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero)),
            capture.Telemetry);

        var queued = ConverterJournal(capture.Telemetry, failsOnRead: false).QueueSnapshot(
            writer,
            store,
            new SalesOrderState { Placed = true, Quantity = 1 },
            2);

        Assert.Null(queued);
        Assert.Single(capture.Logs, log => log.Level == Microsoft.Extensions.Logging.LogLevel.Warning);
        AssertSerializationFailureCounted(capture, "read");
    }

    // A journal whose state's JSON goes through a custom converter that throws FormatException, as DateTime.Parse
    // does, on read or on write: System.Text.Json passes that exception through unwrapped.
    private static AggregateJournal<SalesOrderState, SalesOrderEvent> ConverterJournal(
        JournalTelemetry telemetry,
        bool failsOnRead)
    {
        var built = SalesOrderRegistrations.Build(aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 2));
        var snapshots = built.Snapshots!;
        var throwing = failsOnRead
            ? snapshots with { Deserialize = _ => throw new FormatException("The string 'org-01' isn't a date.") }
            : snapshots with { Serialize = _ => throw new FormatException("The string 'org-01' isn't a date.") };
        return new(
            Stream,
            EventRegistry.Create(SalesOrderRegistration.AggregateType, built),
            Source,
            telemetry,
            SnapshotSettings.Create(throwing));
    }

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> SnapshotJournal(JournalTelemetry? telemetry = null)
    {
        var registration = SalesOrderRegistrations.Build(aggregate => SalesOrderRegistration.ConfigureWithSnapshots(aggregate, every: 2));
        return new(
            Stream,
            EventRegistry.Create(SalesOrderRegistration.AggregateType, registration),
            Source,
            telemetry ?? DiscardedTelemetry.Instance,
            SnapshotSettings.Create(registration.Snapshots!));
    }

    private static JournalSnapshot Snapshot(int version, SalesOrderState state) =>
        new(
            version,
            1,
            StateContractHash.Compute(SalesOrderJson.Default.SalesOrderState),
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(state, SalesOrderJson.Default.SalesOrderState));

    // An order placed, then the given number of lines of quantity 1, as stored events.
    private static async Task SeedAsync(InMemoryJournalStore store, int lines, CancellationToken cancellationToken)
    {
        var journal = Journal();
        List<IJournalEnvelope<SalesOrderEvent>> events = [Record(new OrderPlaced(80.00m, "CHF"), id: 1)];
        for (var i = 0; i < lines; i++)
        {
            events.Add(Record(new OrderLineAdded($"sku-{i}", 1), id: i + 2));
        }

        Assert.True(await journal.AppendAsync(store, events, 0, cancellationToken));
    }

    // A state that can't be serialized is counted once as a failed write, with its reason and error type, and has no
    // span and no duration, as nothing reached the store.
    private static void AssertSerializationFailureCounted(TelemetryCapture capture, string reason)
    {
        var write = Assert.Single(capture.Of("cairn.snapshot.writes"));
        Assert.Equal(
            new Dictionary<string, object?>
            {
                ["cairn.aggregate.type"] = SalesOrderRegistration.AggregateType,
                ["cairn.snapshot.reason"] = reason,
                ["cairn.snapshot.write.outcome"] = "failed",
                ["error.type"] = typeof(FormatException).FullName,
            },
            write.Tags);
        Assert.Equal(1, write.Value);
        Assert.Empty(capture.Of("cairn.snapshot.write.duration"));
        Assert.DoesNotContain(capture.Activities, activity => activity.OperationName == JournalTelemetry.SnapshotWriteActivityName);
    }

    private static bool IsOfStream(EventFixture fixture) => fixture.Stream == Stream;

    private static void Apply(SalesOrderState state, IJournalEnvelope<SalesOrderEvent> envelope) =>
        state.Apply(envelope.Data);

    private static AggregateJournal<SalesOrderState, SalesOrderEvent> Journal(
        Action<JournalAggregateBuilder>? configure = null) =>
        new(Stream, SalesOrderRegistrations.Registry(configure), Source, DiscardedTelemetry.Instance);

    private static IJournalEnvelope<SalesOrderEvent> Record(
        SalesOrderEvent @event,
        int id = 1,
        string organization = "org-01",
        string authType = "app_user",
        string? source = null) =>
        new JournalEnvelope<SalesOrderEvent>
        {
            Data = @event,
            Id = SequentialJournalEventIdGenerator.Id(id),
            Organization = organization,
            OccurredAt = Now,
            RaisedAt = Now,
            AuthType = authType,
            AuthId = "user-01",
            CorrelationId = Correlation,
            TraceParent = TraceParent,
            Source = source,
        };
}
