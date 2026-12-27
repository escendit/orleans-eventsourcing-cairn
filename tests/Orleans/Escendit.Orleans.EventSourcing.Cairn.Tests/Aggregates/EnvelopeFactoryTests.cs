// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Xunit;

/// <summary>
/// Tests the envelopes created when events are raised: their metadata (the id, the times, the organization, the
/// source, the actor, the correlation and causation ids, and the trace context), and their exact type.
/// </summary>
public class EnvelopeFactoryTests
{
    private const string SiloSource = "/sales/order-service";

    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    // 12:00:00.1234567 at +02:00: a tenth of a microsecond past a whole one, and not in UTC.
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.FromHours(2))
        .AddTicks(1_234_567);

    private static readonly DateTimeOffset StoredNow = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private static readonly Guid Correlation = Guid.Parse("01940000-0000-7000-9000-000000000001");

    private static readonly Guid Causation = Guid.Parse("01940000-0000-7000-a000-000000000001");

    private static readonly OrderPlaced Placed = new(120.50m, "EUR");

    private static readonly OrderLineAdded Line = new("sku-1", 2);

    /// <summary>
    /// Gets request contexts without a usable actor: none, only one part, blank parts, or parts that aren't strings.
    /// </summary>
    /// <value>The request context values.</value>
    public static TheoryData<object?, object?> MissingActors { get; } = new()
    {
        { null, null },
        { "app_user", null },
        { null, "user-01" },
        { string.Empty, "user-01" },
        { "app_user", " " },
        { 1, "user-01" },
        { "app_user", 1 },
    };

    /// <summary>
    /// Gets sources a caller can't set: blank, holding white space, a NUL, or a lone surrogate, or not a URI-reference.
    /// </summary>
    /// <value>The sources.</value>
    public static TheoryData<string> InvalidSources { get; } =
        [string.Empty, " ", "/sales/import job", "/sales/import\0", "/sales/import\uD800", "http://[bad"];

    /// <summary>
    /// Gets trace parents that can't be stored: holding white space, a NUL, or a lone surrogate.
    /// </summary>
    /// <value>The trace parents.</value>
    public static TheoryData<string> UnusableTraceParents { get; } =
        [$"{TraceParent} ", "00-0af7651916cd43dd8448eb211c80319c\0", "00-\ud800"];

    /// <summary>
    /// Gets trace states that can't be stored: holding a NUL, or a lone surrogate.
    /// </summary>
    /// <value>The trace states.</value>
    public static TheoryData<string> UnusableTraceStates { get; } = ["vendor=\0", "vendor=\ud800"];

    /// <summary>
    /// Each event gets an id of its own from the generator, which is given the raise time.
    /// </summary>
    [Fact]
    public void GivenTwoEventsWhenCreatingThenEachGetsAnIdForTheRaiseTime()
    {
        var ids = new SequentialJournalEventIdGenerator();

        var envelopes = Create([Placed, Line], Context(), ids);

        Assert.Equal(
            [SequentialJournalEventIdGenerator.Id(1), SequentialJournalEventIdGenerator.Id(2)],
            envelopes.Select(@event => @event.Id));
        Assert.Equal([StoredNow, StoredNow], ids.RaisedAt);
    }

    /// <summary>
    /// The times come from the clock once per raise, in UTC, and truncated to whole microseconds, so they round-trip
    /// through <c>timestamptz</c>. The event occurred when it was raised.
    /// </summary>
    [Fact]
    public void GivenAClockOffUtcAndOffAMicrosecondWhenCreatingThenTheTimesAreUtcInWholeMicroseconds()
    {
        var envelopes = Create([Placed, Line], Context());

        Assert.All(envelopes, @event =>
        {
            Assert.Equal(StoredNow, @event.RaisedAt);
            Assert.Equal(TimeSpan.Zero, @event.RaisedAt.Offset);
            Assert.Equal(@event.RaisedAt, @event.OccurredAt);
            Assert.Equal(TimeSpan.Zero, @event.OccurredAt.Offset);
        });
    }

    /// <summary>
    /// The events, the organization, the actor, the correlation and causation ids, and the trace context are carried.
    /// </summary>
    [Fact]
    public void GivenAFullRequestContextWhenCreatingThenEveryValueIsCarried()
    {
        var context = Context(
            (JournalRequestContext.CorrelationId, Correlation),
            (JournalRequestContext.CausationId, Causation),
            (JournalRequestContext.TraceParent, TraceParent),
            (JournalRequestContext.TraceState, "vendor=value"));

        var envelope = Assert.Single(Create([Placed], context));

        Assert.Same(Placed, envelope.Data);
        Assert.Equal("org-01", envelope.Organization);
        Assert.Equal(("app_user", "user-01"), (envelope.AuthType, envelope.AuthId));
        Assert.Equal((Correlation, Causation), (envelope.CorrelationId, envelope.CausationId));
        Assert.Equal((TraceParent, "vendor=value"), (envelope.TraceParent, envelope.TraceState));
    }

    /// <summary>
    /// A correlation or causation id may be a string that holds a <see cref="Guid"/>, as across a non-.NET hop.
    /// </summary>
    [Fact]
    public void GivenIdsAsStringsWhenCreatingThenTheyAreParsed()
    {
        var context = Context(
            (JournalRequestContext.CorrelationId, Correlation.ToString()),
            (JournalRequestContext.CausationId, Causation.ToString()));

        var envelope = Assert.Single(Create([Placed], context));

        Assert.Equal((Correlation, Causation), (envelope.CorrelationId, envelope.CausationId));
    }

    /// <summary>
    /// The optional values are <see langword="null"/> when the request context doesn't hold them.
    /// </summary>
    [Fact]
    public void GivenOnlyAnActorWhenCreatingThenTheOptionalValuesAreNull()
    {
        var envelope = Assert.Single(Create([Placed], Context()));

        Assert.Null(envelope.CorrelationId);
        Assert.Null(envelope.CausationId);
        Assert.Null(envelope.TraceParent);
        Assert.Null(envelope.TraceState);
    }

    /// <summary>
    /// A command called without an actor is rejected: no stored event has an invented actor.
    /// </summary>
    /// <param name="authType">The actor type in the request context.</param>
    /// <param name="authId">The actor id in the request context.</param>
    [Theory]
    [MemberData(nameof(MissingActors))]
    public void GivenNoUsableActorWhenCreatingThenThrows(object? authType, object? authId)
    {
        var context = new Dictionary<string, object?>
        {
            [JournalRequestContext.AuthType] = authType,
            [JournalRequestContext.AuthId] = authId,
        };

        var exception = Assert.Throws<InvalidOperationException>(() => Create([Placed], context));

        Assert.Contains(nameof(JournalRequestContext.SetActor), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A correlation or causation id that isn't a <see cref="Guid"/> is rejected, naming its key.
    /// </summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [InlineData(JournalRequestContext.CorrelationId, "not-a-guid")]
    [InlineData(JournalRequestContext.CausationId, 42)]
    public void GivenAnIdThatIsNotAGuidWhenCreatingThenThrows(string key, object value)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Create([Placed], Context((key, value))));

        Assert.Contains($"'{key}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The trace context is optional: a trace parent that can't be stored is dropped, with its trace state, which
    /// means nothing without it, and the command still raises.
    /// </summary>
    /// <param name="traceParent">The trace parent in the request context.</param>
    [Theory]
    [MemberData(nameof(UnusableTraceParents))]
    public void GivenAnUnusableTraceParentWhenCreatingThenTheTraceContextIsDropped(string traceParent)
    {
        var envelope = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, traceParent), (JournalRequestContext.TraceState, "vendor=value"))));

        Assert.Null(envelope.TraceParent);
        Assert.Null(envelope.TraceState);
    }

    /// <summary>
    /// A trace state that can't be stored is dropped on its own, and the trace parent is kept.
    /// </summary>
    /// <param name="traceState">The trace state in the request context.</param>
    [Theory]
    [MemberData(nameof(UnusableTraceStates))]
    public void GivenAnUnusableTraceStateWhenCreatingThenOnlyItIsDropped(string traceState)
    {
        var envelope = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, traceState))));

        Assert.Equal(TraceParent, envelope.TraceParent);
        Assert.Null(envelope.TraceState);
    }

    /// <summary>
    /// A trace parent that isn't a string is dropped, with its trace state.
    /// </summary>
    [Fact]
    public void GivenATraceParentThatIsNotAStringWhenCreatingThenTheTraceContextIsDropped()
    {
        var envelope = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, 42), (JournalRequestContext.TraceState, "vendor=value"))));

        Assert.Null(envelope.TraceParent);
        Assert.Null(envelope.TraceState);
    }

    /// <summary>
    /// A trace state that isn't a string is dropped on its own.
    /// </summary>
    [Fact]
    public void GivenATraceStateThatIsNotAStringWhenCreatingThenOnlyItIsDropped()
    {
        var envelope = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, 42))));

        Assert.Equal(TraceParent, envelope.TraceParent);
        Assert.Null(envelope.TraceState);
    }

    /// <summary>
    /// A W3C trace state list, with its commas, equals signs, and the optional white space around its members, is kept
    /// as it is.
    /// </summary>
    [Fact]
    public void GivenATraceStateListWithSpacesWhenCreatingThenItIsKept()
    {
        const string traceState = "rojo=00f067aa0ba902b7, congo=t61rcWkgMzE,\tvendor@tenant=a b";

        var envelope = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, traceState))));

        Assert.Equal(traceState, envelope.TraceState);
    }

    /// <summary>
    /// Each event is put in an envelope of its exact registered type, so a state can take the envelope of its own type.
    /// </summary>
    [Fact]
    public void GivenTwoEventsWhenCreatingThenEachEnvelopeHasItsEventsExactType()
    {
        var envelopes = Create([Placed, Line], Context());

        Assert.Collection(
            envelopes,
            placed => Assert.Same(Placed, Assert.IsType<JournalEnvelope<OrderPlaced>>(placed).Data),
            line => Assert.Same(Line, Assert.IsType<JournalEnvelope<OrderLineAdded>>(line).Data));
    }

    /// <summary>
    /// An envelope is one of every type its event derives from, at any depth, and of none of its siblings.
    /// </summary>
    [Fact]
    public void GivenAnEventTwoLevelsDownWhenCreatingThenItsEnvelopeIsOneOfEveryLevelAboveIt()
    {
        var registry = EventRegistry.Create(
            StampedOrderRegistration.AggregateType,
            SalesOrderRegistrations.Build<SalesOrderGrain>(StampedOrderRegistration.Configure));

        var envelope = Assert.Single(EnvelopeFactory.Create<StampedEvent>(
            [new StampedLineAdded("sku-1", 2)],
            "org-01",
            SiloSource,
            new FixedTimeProvider(Now),
            new SequentialJournalEventIdGenerator(),
            key => Context().GetValueOrDefault(key),
            (metadata, @event) => (IJournalEnvelope<StampedEvent>)registry.Envelop(metadata, @event)));

        Assert.IsType<IJournalEnvelope<StampedLineAdded>>(envelope, exactMatch: false);
        Assert.IsType<IJournalEnvelope<StampedLineEvent>>(envelope, exactMatch: false);
        Assert.IsType<IJournalEnvelope<StampedEvent>>(envelope, exactMatch: false);
        Assert.IsType<IJournalEnvelope<IJournalEvent>>(envelope, exactMatch: false);
        Assert.False(envelope is IJournalEnvelope<StampedLineRemoved>);
        Assert.False(envelope is IJournalEnvelope<StampedOrderPlaced>);
    }

    /// <summary>
    /// An event whose type isn't registered fails the command, naming its type.
    /// </summary>
    [Fact]
    public void GivenAnUnregisteredEventWhenCreatingThenThrowsNamingItsType()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Create([new UnregisteredSalesOrderEvent()], Context()));

        Assert.Contains(nameof(UnregisteredSalesOrderEvent), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Without a source in the request context, every event has the silo's.
    /// </summary>
    [Fact]
    public void GivenNoSourceWhenCreatingThenEveryEventHasTheSilosSource()
    {
        var envelopes = Create([Placed, Line], Context());

        Assert.All(envelopes, envelope => Assert.Equal(SiloSource, envelope.Source));
    }

    /// <summary>
    /// A source the caller set is every event's source, in place of the silo's.
    /// </summary>
    [Fact]
    public void GivenASourceWhenCreatingThenEveryEventHasIt()
    {
        var envelopes = Create([Placed, Line], Context((JournalRequestContext.Source, "/sales/import")));

        Assert.All(envelopes, envelope => Assert.Equal("/sales/import", envelope.Source));
    }

    /// <summary>
    /// A source that can't be stored fails the command, naming its key: the caller asked for it, so it isn't dropped.
    /// </summary>
    /// <param name="source">The source in the request context.</param>
    [Theory]
    [MemberData(nameof(InvalidSources))]
    public void GivenAnInvalidSourceWhenCreatingThenThrowsNamingItsKey(string source)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => Create([Placed], Context((JournalRequestContext.Source, source))));

        Assert.Contains($"'{JournalRequestContext.Source}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A source that isn't a string fails the command, naming its key.
    /// </summary>
    [Fact]
    public void GivenASourceThatIsNotAStringWhenCreatingThenThrowsNamingItsKey()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => Create([Placed], Context((JournalRequestContext.Source, new Uri("/sales/import", UriKind.Relative)))));

        Assert.Contains($"'{JournalRequestContext.Source}'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A null event is a programming error in the command.
    /// </summary>
    [Fact]
    public void GivenANullEventWhenCreatingThenThrows()
    {
        Assert.Throws<ArgumentException>(() => Create([Placed, null!], Context()));
    }

    private static Dictionary<string, object?> Context(params (string Key, object? Value)[] values)
    {
        var context = new Dictionary<string, object?>
        {
            [JournalRequestContext.AuthType] = "app_user",
            [JournalRequestContext.AuthId] = "user-01",
        };
        foreach (var (key, value) in values)
        {
            context[key] = value;
        }

        return context;
    }

    private static IReadOnlyList<IJournalEnvelope<SalesOrderEvent>> Create(
        SalesOrderEvent[] events,
        Dictionary<string, object?> context,
        IJournalEventIdGenerator? ids = null)
    {
        var registry = SalesOrderRegistrations.Registry();
        return EnvelopeFactory.Create(
            events,
            "org-01",
            SiloSource,
            new FixedTimeProvider(Now),
            ids ?? new SequentialJournalEventIdGenerator(),
            key => context.GetValueOrDefault(key),
            (metadata, @event) => (IJournalEnvelope<SalesOrderEvent>)registry.Envelop(metadata, @event));
    }

    // A sales order event that isn't registered.
    private sealed record UnregisteredSalesOrderEvent : SalesOrderEvent;
}
