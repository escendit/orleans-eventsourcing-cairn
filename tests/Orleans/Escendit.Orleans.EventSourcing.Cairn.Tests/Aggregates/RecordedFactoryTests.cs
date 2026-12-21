// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests the metadata created when events are raised: the id, the times, the organization, the actor, the
/// correlation and causation ids, and the trace context.
/// </summary>
public class RecordedFactoryTests
{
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

        var recorded = Create([Placed, Line], Context(), ids);

        Assert.Equal(
            [SequentialJournalEventIdGenerator.Id(1), SequentialJournalEventIdGenerator.Id(2)],
            recorded.Select(@event => @event.Id));
        Assert.Equal([StoredNow, StoredNow], ids.RaisedAt);
    }

    /// <summary>
    /// The times come from the clock once per raise, in UTC, and truncated to whole microseconds, so they round-trip
    /// through <c>timestamptz</c>. The event occurred when it was raised.
    /// </summary>
    [Fact]
    public void GivenAClockOffUtcAndOffAMicrosecondWhenCreatingThenTheTimesAreUtcInWholeMicroseconds()
    {
        var recorded = Create([Placed, Line], Context());

        Assert.All(recorded, @event =>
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

        var recorded = Assert.Single(Create([Placed], context));

        Assert.Same(Placed, recorded.Event);
        Assert.Equal("org-01", recorded.Organization);
        Assert.Equal(("app_user", "user-01"), (recorded.AuthType, recorded.AuthId));
        Assert.Equal((Correlation, Causation), (recorded.CorrelationId, recorded.CausationId));
        Assert.Equal((TraceParent, "vendor=value"), (recorded.TraceParent, recorded.TraceState));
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

        var recorded = Assert.Single(Create([Placed], context));

        Assert.Equal((Correlation, Causation), (recorded.CorrelationId, recorded.CausationId));
    }

    /// <summary>
    /// The optional values are <see langword="null"/> when the request context doesn't hold them.
    /// </summary>
    [Fact]
    public void GivenOnlyAnActorWhenCreatingThenTheOptionalValuesAreNull()
    {
        var recorded = Assert.Single(Create([Placed], Context()));

        Assert.Null(recorded.CorrelationId);
        Assert.Null(recorded.CausationId);
        Assert.Null(recorded.TraceParent);
        Assert.Null(recorded.TraceState);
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
        var recorded = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, traceParent), (JournalRequestContext.TraceState, "vendor=value"))));

        Assert.Null(recorded.TraceParent);
        Assert.Null(recorded.TraceState);
    }

    /// <summary>
    /// A trace state that can't be stored is dropped on its own, and the trace parent is kept.
    /// </summary>
    /// <param name="traceState">The trace state in the request context.</param>
    [Theory]
    [MemberData(nameof(UnusableTraceStates))]
    public void GivenAnUnusableTraceStateWhenCreatingThenOnlyItIsDropped(string traceState)
    {
        var recorded = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, traceState))));

        Assert.Equal(TraceParent, recorded.TraceParent);
        Assert.Null(recorded.TraceState);
    }

    /// <summary>
    /// A trace parent that isn't a string is dropped, with its trace state.
    /// </summary>
    [Fact]
    public void GivenATraceParentThatIsNotAStringWhenCreatingThenTheTraceContextIsDropped()
    {
        var recorded = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, 42), (JournalRequestContext.TraceState, "vendor=value"))));

        Assert.Null(recorded.TraceParent);
        Assert.Null(recorded.TraceState);
    }

    /// <summary>
    /// A trace state that isn't a string is dropped on its own.
    /// </summary>
    [Fact]
    public void GivenATraceStateThatIsNotAStringWhenCreatingThenOnlyItIsDropped()
    {
        var recorded = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, 42))));

        Assert.Equal(TraceParent, recorded.TraceParent);
        Assert.Null(recorded.TraceState);
    }

    /// <summary>
    /// A W3C trace state list, with its commas, equals signs, and the optional white space around its members, is kept
    /// as it is.
    /// </summary>
    [Fact]
    public void GivenATraceStateListWithSpacesWhenCreatingThenItIsKept()
    {
        const string traceState = "rojo=00f067aa0ba902b7, congo=t61rcWkgMzE,\tvendor@tenant=a b";

        var recorded = Assert.Single(Create(
            [Placed],
            Context((JournalRequestContext.TraceParent, TraceParent), (JournalRequestContext.TraceState, traceState))));

        Assert.Equal(traceState, recorded.TraceState);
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

    private static IReadOnlyList<Recorded<SalesOrderEvent>> Create(
        SalesOrderEvent[] events,
        Dictionary<string, object?> context,
        IJournalEventIdGenerator? ids = null) =>
        RecordedFactory.Create(
            events,
            "org-01",
            new FixedTimeProvider(Now),
            ids ?? new SequentialJournalEventIdGenerator(),
            key => context.GetValueOrDefault(key));
}
