// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Journal;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Xunit;

/// <summary>
/// Tests which streams, versions, and events a journal store accepts.
/// </summary>
public class JournalEventGuardTests
{
    private static readonly JournalStreamId Stream = new("sales.order", "org-01", "order-01");

    private static readonly DateTimeOffset Time = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Gets values that aren't set: empty or white space.
    /// </summary>
    /// <value>The values.</value>
    public static TheoryData<string> BlankValues { get; } = [string.Empty, " ", "\t"];

    /// <summary>
    /// Gets CloudEvent sources that aren't valid, with the start of their problem's description.
    /// </summary>
    /// <value>The sources and their problems.</value>
    public static TheoryData<string, string> InvalidSources { get; } = new()
    {
        { string.Empty, "is empty" },
        { " ", "is empty" },
        { "/sales/order service", "holds white space" },
        { "/sales/order\0", "holds a NUL" },
        { "/sales/order\uD800", "holds a lone surrogate" },
        { "http://[bad", "'http://[bad' isn't a URI-reference" },
    };

    /// <summary>
    /// Gets organizations or aggregate ids that aren't valid: one byte too long in UTF-8 (in ASCII, and through a
    /// multi-byte character), holding a NUL, or holding a lone surrogate.
    /// </summary>
    /// <value>The values.</value>
    public static TheoryData<string> InvalidKeyParts { get; } =
    [
        new string('a', JournalEventGuard.MaxKeyPartBytes + 1),
        new string('a', JournalEventGuard.MaxKeyPartBytes - 1) + "é",
        "org\0x",
        "\0",
        "x\uD800y",
        "x\uDC00",
        "\uD83D",
    ];

    /// <summary>
    /// Gets organizations that aren't valid: the invalid key parts, and any holding a <c>/</c>.
    /// </summary>
    /// <value>The values.</value>
    public static TheoryData<string> InvalidOrganizations { get; } =
        [.. InvalidKeyParts.Select(row => row.Data), "org/01", "/", "org-01/"];

    /// <summary>
    /// Gets the names of the event's text attributes, each stored in a <c>text</c> column.
    /// </summary>
    /// <value>The attribute names.</value>
    public static TheoryData<string> TextAttributes { get; } =
    [
        nameof(JournalEvent.Source),
        nameof(JournalEvent.Type),
        nameof(JournalEvent.DataContentType),
        nameof(JournalEvent.DataSchema),
        nameof(JournalEvent.PartitionKey),
        nameof(JournalEvent.DataRef),
        nameof(JournalEvent.TraceParent),
        nameof(JournalEvent.TraceState),
        nameof(JournalEvent.AuthType),
        nameof(JournalEvent.AuthId),
    ];

    /// <summary>
    /// Gets each text attribute with each value PostgreSQL can't store: a NUL, and lone surrogates.
    /// </summary>
    /// <value>The attribute names and values.</value>
    public static TheoryData<string, string> UnstorableTextAttributes { get; } =
        [.. TextAttributes.SelectMany(
            row => new[] { "user\0", "x\uD800y", "x\uDC00" }.Select(value => (row.Data, value)))];

    /// <summary>
    /// Gets each attribute whose real values never hold white space, with values that hold some: a space, a tab, a
    /// line break, and a no-break space, inside or at either end.
    /// </summary>
    /// <value>The attribute names and values.</value>
    public static TheoryData<string, string> WhiteSpaceInTokenAttributes { get; } =
        [.. new[]
        {
            nameof(JournalEvent.Source),
            nameof(JournalEvent.Type),
            nameof(JournalEvent.DataSchema),
            nameof(JournalEvent.DataRef),
            nameof(JournalEvent.TraceParent),
            nameof(JournalEvent.AuthType),
        }.SelectMany(attribute => new[] { "a b", "a\tb", " a", "a\n", "a b" }.Select(value => (attribute, value)))];

    /// <summary>
    /// Gets the actor id and the partition key, each with values that are empty or only white space.
    /// </summary>
    /// <value>The attribute names and values.</value>
    public static TheoryData<string, string> BlankAuthIdsAndPartitionKeys { get; } =
        [.. new[] { nameof(JournalEvent.AuthId), nameof(JournalEvent.PartitionKey) }
            .SelectMany(attribute => new[] { string.Empty, " ", "\t\n", " " }.Select(value => (attribute, value)))];

    /// <summary>
    /// Gets times that wouldn't round-trip through <c>timestamptz</c> unchanged: a non-zero offset, or a fraction of
    /// a microsecond.
    /// </summary>
    /// <value>The times.</value>
    public static TheoryData<DateTimeOffset> UnstorableTimes { get; } =
    [
        new DateTimeOffset(2026, 12, 21, 13, 0, 0, TimeSpan.FromHours(1)),
        Time.AddTicks(1),
        Time.AddTicks(9),
    ];

    /// <summary>
    /// Gets snapshots a store rejects, each with what's wrong with it.
    /// </summary>
    /// <value>The snapshots.</value>
    public static TheoryData<int, int, string, string, string> InvalidSnapshots { get; } = new()
    {
        { 0, 1, "abc", "{}", "version" },
        { -1, 1, "abc", "{}", "version" },
        { 1, 0, "abc", "{}", "state version" },
        { 1, 1, string.Empty, "{}", "no state hash" },
        { 1, 1, "a b", "{}", "white space" },
        { 1, 1, "a\0b", "{}", "NUL" },
        { 1, 1, "abc", string.Empty, "no data" },
    };

    /// <summary>
    /// A snapshot at a version, of a state version, with a state hash and data, is accepted.
    /// </summary>
    [Fact]
    public void GivenValidSnapshotWhenCheckingThenAccepts()
    {
        var snapshot = new JournalSnapshot(3, 1, "abc", "{}"u8.ToArray());

        var exception = Record.Exception(() => JournalEventGuard.CheckSnapshot(Stream, snapshot));

        Assert.Null(exception);
    }

    /// <summary>
    /// A snapshot that a store couldn't store, or shouldn't, is rejected, naming the snapshot and what's wrong.
    /// </summary>
    /// <param name="version">The snapshot's version.</param>
    /// <param name="stateVersion">Its state version.</param>
    /// <param name="stateHash">Its state hash.</param>
    /// <param name="data">Its data, as UTF-8 text.</param>
    /// <param name="problem">A phrase the message names.</param>
    [Theory]
    [MemberData(nameof(InvalidSnapshots))]
    public void GivenInvalidSnapshotWhenCheckingThenThrowsArgumentException(
        int version,
        int stateVersion,
        string stateHash,
        string data,
        string problem)
    {
        var snapshot = new JournalSnapshot(version, stateVersion, stateHash, System.Text.Encoding.UTF8.GetBytes(data));

        var exception = Assert.Throws<ArgumentException>(() => JournalEventGuard.CheckSnapshot(Stream, snapshot));

        Assert.Equal("snapshot", exception.ParamName);
        Assert.Contains(problem, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A snapshot of an invalid stream is rejected, naming the stream.
    /// </summary>
    [Fact]
    public void GivenSnapshotOfInvalidStreamWhenCheckingThenThrowsArgumentException()
    {
        var snapshot = new JournalSnapshot(1, 1, "abc", "{}"u8.ToArray());

        var exception = Assert.Throws<ArgumentException>(
            () => JournalEventGuard.CheckSnapshot(Stream with { Organization = "org/01" }, snapshot));

        Assert.Equal("stream", exception.ParamName);
    }

    /// <summary>
    /// A valid append, at microsecond precision in UTC, is accepted.
    /// </summary>
    [Fact]
    public void GivenValidAppendWhenCheckingThenAccepts()
    {
        JournalEvent[] events = [CreateEvent(), CreateEvent() with { OccurredAt = Time.AddMicroseconds(1) }];

        var exception = Record.Exception(() => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Null(exception);
    }

    /// <summary>
    /// A blank aggregate type is rejected.
    /// </summary>
    /// <param name="aggregateType">The aggregate type.</param>
    [Theory]
    [MemberData(nameof(BlankValues))]
    public void GivenBlankAggregateTypeWhenCheckingThenThrowsArgumentException(string aggregateType)
    {
        var stream = Stream with { AggregateType = aggregateType };

        Assert.Throws<ArgumentException>("stream", () => JournalEventGuard.CheckStream(stream));
    }

    /// <summary>
    /// A blank organization in the stream is rejected.
    /// </summary>
    /// <param name="organization">The organization.</param>
    [Theory]
    [MemberData(nameof(BlankValues))]
    public void GivenBlankOrganizationWhenCheckingStreamThenThrowsArgumentException(string organization)
    {
        var stream = Stream with { Organization = organization };

        Assert.Throws<ArgumentException>("stream", () => JournalEventGuard.CheckStream(stream));
    }

    /// <summary>
    /// A blank aggregate id is rejected.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    [Theory]
    [MemberData(nameof(BlankValues))]
    public void GivenBlankAggregateIdWhenCheckingThenThrowsArgumentException(string aggregateId)
    {
        var stream = Stream with { AggregateId = aggregateId };

        Assert.Throws<ArgumentException>("stream", () => JournalEventGuard.CheckStream(stream));
    }

    /// <summary>
    /// A default stream, with nothing set, is rejected.
    /// </summary>
    [Fact]
    public void GivenDefaultStreamWhenCheckingThenThrowsArgumentException() =>
        Assert.Throws<ArgumentException>("stream", () => JournalEventGuard.CheckStream(default));

    /// <summary>
    /// An organization or aggregate id in any script, within the length limit, is accepted: keys are UTF-8, not
    /// ASCII only. An aggregate id may hold <c>/</c>.
    /// </summary>
    /// <param name="organization">The organization.</param>
    /// <param name="aggregateId">The aggregate id.</param>
    [Theory]
    [InlineData("org-01", "order-01")]
    [InlineData("zürich-ä", "auftrag-é😀")]
    [InlineData("東京", "注文/2026/01")]
    public void GivenUtf8KeyPartsWhenCheckingStreamThenAccepts(string organization, string aggregateId)
    {
        var stream = Stream with { Organization = organization, AggregateId = aggregateId };

        var exception = Record.Exception(() => JournalEventGuard.CheckStream(stream));

        Assert.Null(exception);
    }

    /// <summary>
    /// An organization or aggregate id of exactly <see cref="JournalEventGuard.MaxKeyPartBytes"/> UTF-8 bytes is
    /// accepted, counting a multi-byte character by its bytes.
    /// </summary>
    [Fact]
    public void GivenKeyPartsAtMaxBytesWhenCheckingStreamThenAccepts()
    {
        var organization = new string('o', JournalEventGuard.MaxKeyPartBytes - 2) + "é";
        var aggregateId = new string('a', JournalEventGuard.MaxKeyPartBytes);
        var stream = Stream with { Organization = organization, AggregateId = aggregateId };

        var exception = Record.Exception(() => JournalEventGuard.CheckStream(stream));

        Assert.Null(exception);
    }

    /// <summary>
    /// An organization that's too long, holds a NUL, isn't well-formed UTF-16 (so has no UTF-8 form), or holds a
    /// <c>/</c> (which would make the grain key ambiguous) is rejected, for a stream and for erasure.
    /// </summary>
    /// <param name="organization">The organization.</param>
    [Theory]
    [MemberData(nameof(InvalidOrganizations))]
    public void GivenInvalidOrganizationWhenCheckingThenThrowsArgumentException(string organization)
    {
        Assert.Throws<ArgumentException>(
            "stream",
            () => JournalEventGuard.CheckStream(Stream with { Organization = organization }));
        Assert.Throws<ArgumentException>(nameof(organization), () => JournalEventGuard.CheckOrganization(organization));
    }

    /// <summary>
    /// An aggregate id that's too long, holds a NUL, or isn't well-formed UTF-16 is rejected.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    [Theory]
    [MemberData(nameof(InvalidKeyParts))]
    public void GivenInvalidAggregateIdWhenCheckingStreamThenThrowsArgumentException(string aggregateId) =>
        Assert.Throws<ArgumentException>(
            "stream",
            () => JournalEventGuard.CheckStream(Stream with { AggregateId = aggregateId }));

    /// <summary>
    /// The append checks its stream too.
    /// </summary>
    [Fact]
    public void GivenBlankStreamWhenCheckingAppendThenThrowsArgumentException() =>
        Assert.Throws<ArgumentException>("stream", () => JournalEventGuard.CheckAppend(default, 0, [CreateEvent()]));

    /// <summary>
    /// A blank organization is rejected for erasure.
    /// </summary>
    /// <param name="blank">The blank organization.</param>
    [Theory]
    [MemberData(nameof(BlankValues))]
    public void GivenBlankOrganizationWhenCheckingThenThrowsArgumentException(string blank) =>
        Assert.Throws<ArgumentException>("organization", () => JournalEventGuard.CheckOrganization(blank));

    /// <summary>
    /// A null organization is rejected for erasure.
    /// </summary>
    [Fact]
    public void GivenNullOrganizationWhenCheckingThenThrowsArgumentNullException() =>
        Assert.Throws<ArgumentNullException>("organization", () => JournalEventGuard.CheckOrganization(null!));

    /// <summary>
    /// A negative expected version is rejected: a new aggregate is at version 0.
    /// </summary>
    [Fact]
    public void GivenNegativeExpectedVersionWhenCheckingThenThrowsArgumentOutOfRangeException() =>
        Assert.Throws<ArgumentOutOfRangeException>(
            "expectedVersion",
            () => JournalEventGuard.CheckAppend(Stream, -1, [CreateEvent()]));

    /// <summary>
    /// An append whose last version wouldn't fit an <see cref="int"/> is rejected.
    /// </summary>
    [Fact]
    public void GivenVersionOverflowWhenCheckingThenThrowsArgumentOutOfRangeException() =>
        Assert.Throws<ArgumentOutOfRangeException>(
            "expectedVersion",
            () => JournalEventGuard.CheckAppend(Stream, int.MaxValue - 1, [CreateEvent(), CreateEvent()]));

    /// <summary>
    /// An append that ends exactly at <see cref="int.MaxValue"/> is accepted.
    /// </summary>
    [Fact]
    public void GivenLastVersionAtIntMaxValueWhenCheckingThenAccepts()
    {
        var exception = Record.Exception(
            () => JournalEventGuard.CheckAppend(Stream, int.MaxValue - 1, [CreateEvent()]));

        Assert.Null(exception);
    }

    /// <summary>
    /// An append with no events is rejected.
    /// </summary>
    [Fact]
    public void GivenNoEventsWhenCheckingThenThrowsArgumentException() =>
        Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, []));

    /// <summary>
    /// A null list of events is rejected.
    /// </summary>
    [Fact]
    public void GivenNullEventsWhenCheckingThenThrowsArgumentNullException() =>
        Assert.Throws<ArgumentNullException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, null!));

    /// <summary>
    /// A null event in the list is rejected.
    /// </summary>
    [Fact]
    public void GivenNullEventWhenCheckingThenThrowsArgumentException() =>
        Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, [CreateEvent(), null!]));

    /// <summary>
    /// An <c>occurred_at</c> that wouldn't round-trip unchanged is rejected, not silently normalized.
    /// </summary>
    /// <param name="occurredAt">The time.</param>
    [Theory]
    [MemberData(nameof(UnstorableTimes))]
    public void GivenUnstorableOccurredAtWhenCheckingThenThrowsArgumentException(DateTimeOffset occurredAt)
    {
        JournalEvent[] events = [CreateEvent() with { OccurredAt = occurredAt }];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(nameof(JournalEvent.OccurredAt), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A <c>raised_at</c> that wouldn't round-trip unchanged is rejected, not silently normalized.
    /// </summary>
    /// <param name="raisedAt">The time.</param>
    [Theory]
    [MemberData(nameof(UnstorableTimes))]
    public void GivenUnstorableRaisedAtWhenCheckingThenThrowsArgumentException(DateTimeOffset raisedAt)
    {
        JournalEvent[] events = [CreateEvent() with { RaisedAt = raisedAt }];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(nameof(JournalEvent.RaisedAt), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event without one of the required CloudEvent attributes is rejected.
    /// </summary>
    /// <param name="attribute">The attribute left out.</param>
    [Theory]
    [InlineData(nameof(JournalEvent.Source))]
    [InlineData(nameof(JournalEvent.Type))]
    [InlineData(nameof(JournalEvent.DataContentType))]
    [InlineData(nameof(JournalEvent.AuthType))]
    [InlineData(nameof(JournalEvent.AuthId))]
    public void GivenMissingRequiredAttributeWhenCheckingThenThrowsArgumentException(string attribute)
    {
        var valid = CreateEvent();
        var @event = attribute switch
        {
            nameof(JournalEvent.Source) => valid with { Source = null! },
            nameof(JournalEvent.Type) => valid with { Type = null! },
            nameof(JournalEvent.DataContentType) => valid with { DataContentType = null! },
            nameof(JournalEvent.AuthType) => valid with { AuthType = null! },
            _ => valid with { AuthId = null! },
        };

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, [@event]));

        Assert.Contains(attribute, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event with one of the required CloudEvent attributes empty is rejected: CloudEvents requires them to be
    /// non-empty.
    /// </summary>
    /// <param name="attribute">The attribute left empty.</param>
    [Theory]
    [InlineData(nameof(JournalEvent.Source))]
    [InlineData(nameof(JournalEvent.Type))]
    [InlineData(nameof(JournalEvent.DataContentType))]
    [InlineData(nameof(JournalEvent.AuthType))]
    [InlineData(nameof(JournalEvent.AuthId))]
    public void GivenEmptyRequiredAttributeWhenCheckingThenThrowsArgumentException(string attribute)
    {
        var valid = CreateEvent();
        var @event = attribute switch
        {
            nameof(JournalEvent.Source) => valid with { Source = string.Empty },
            nameof(JournalEvent.Type) => valid with { Type = string.Empty },
            nameof(JournalEvent.DataContentType) => valid with { DataContentType = string.Empty },
            nameof(JournalEvent.AuthType) => valid with { AuthType = string.Empty },
            _ => valid with { AuthId = string.Empty },
        };

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, [@event]));

        Assert.Contains(attribute, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event without an id is rejected: the id comes from the injected generator, never a default.
    /// </summary>
    [Fact]
    public void GivenEmptyIdWhenCheckingThenThrowsArgumentException()
    {
        JournalEvent[] events = [CreateEvent() with { Id = Guid.Empty }];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(nameof(JournalEvent.Id), exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An event whose text attribute holds a NUL (which PostgreSQL's <c>text</c> can't hold) or a lone surrogate
    /// (which has no UTF-8 form) is rejected, naming the attribute.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [MemberData(nameof(UnstorableTextAttributes))]
    public void GivenUnstorableTextAttributeWhenCheckingThenThrowsArgumentException(string attribute, string value)
    {
        JournalEvent[] events = [WithText(CreateEvent(), attribute, value)];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(attribute, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Text attributes in any script are accepted: they're UTF-8, not ASCII only.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    [Theory]
    [MemberData(nameof(TextAttributes))]
    public void GivenUtf8TextAttributeWhenCheckingThenAccepts(string attribute)
    {
        JournalEvent[] events = [WithText(CreateEvent(), attribute, "zoë😀東京/2026")];

        var exception = Record.Exception(() => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Null(exception);
    }

    /// <summary>
    /// White space inside the attributes whose real values hold it (<c>application/json; charset=utf-8</c>, a
    /// <c>tracestate</c> list) or may hold it (an actor id, a partition key) is accepted.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    [Theory]
    [InlineData(nameof(JournalEvent.DataContentType))]
    [InlineData(nameof(JournalEvent.TraceState))]
    [InlineData(nameof(JournalEvent.AuthId))]
    [InlineData(nameof(JournalEvent.PartitionKey))]
    public void GivenInnerWhiteSpaceWhereAllowedWhenCheckingThenAccepts(string attribute)
    {
        JournalEvent[] events = [WithText(CreateEvent(), attribute, "a b,\tc; d=e")];

        var exception = Record.Exception(() => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Null(exception);
    }

    /// <summary>
    /// White space anywhere in an attribute whose real values never hold it (a type, an actor type, a URI, a
    /// <c>traceparent</c>) is rejected, naming the attribute: it's a bug in the code that built the value.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [MemberData(nameof(WhiteSpaceInTokenAttributes))]
    public void GivenWhiteSpaceInTokenAttributeWhenCheckingThenThrowsArgumentException(string attribute, string value)
    {
        JournalEvent[] events = [WithText(CreateEvent(), attribute, value)];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(attribute, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An actor id or a partition key that's empty or only white space is rejected, naming the attribute.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    /// <param name="value">The value.</param>
    [Theory]
    [MemberData(nameof(BlankAuthIdsAndPartitionKeys))]
    public void GivenBlankAuthIdOrPartitionKeyWhenCheckingThenThrowsArgumentException(string attribute, string value)
    {
        JournalEvent[] events = [WithText(CreateEvent(), attribute, value)];

        var exception = Assert.Throws<ArgumentException>("events", () => JournalEventGuard.CheckAppend(Stream, 0, events));

        Assert.Contains(attribute, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A relative or an absolute URI-reference with no white space is a valid CloudEvent <c>source</c>.
    /// </summary>
    /// <param name="source">The source.</param>
    [Theory]
    [InlineData("/sales/order-service")]
    [InlineData("urn:example:sales")]
    [InlineData("https://example.com/sales")]
    public void GivenAUriReferenceWhenFindingASourceProblemThenFindsNone(string source) =>
        Assert.Null(JournalEventGuard.FindSourceProblem(source));

    /// <summary>
    /// A source that's blank, holds white space, a NUL, or a lone surrogate, or isn't a URI-reference, has a problem.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <param name="problem">The start of the problem's description.</param>
    [Theory]
    [MemberData(nameof(InvalidSources))]
    public void GivenAnInvalidSourceWhenFindingASourceProblemThenFindsIt(string source, string problem)
    {
        var found = JournalEventGuard.FindSourceProblem(source);

        Assert.NotNull(found);
        Assert.StartsWith(problem, found, StringComparison.Ordinal);
    }

    private static JournalEvent WithText(JournalEvent @event, string attribute, string value) =>
        attribute switch
        {
            nameof(JournalEvent.Source) => @event with { Source = value },
            nameof(JournalEvent.Type) => @event with { Type = value },
            nameof(JournalEvent.DataContentType) => @event with { DataContentType = value },
            nameof(JournalEvent.DataSchema) => @event with { DataSchema = value },
            nameof(JournalEvent.PartitionKey) => @event with { PartitionKey = value },
            nameof(JournalEvent.DataRef) => @event with { DataRef = value },
            nameof(JournalEvent.TraceParent) => @event with { TraceParent = value },
            nameof(JournalEvent.TraceState) => @event with { TraceState = value },
            nameof(JournalEvent.AuthType) => @event with { AuthType = value },
            nameof(JournalEvent.AuthId) => @event with { AuthId = value },
            _ => throw new ArgumentOutOfRangeException(nameof(attribute), attribute, "Not a text attribute."),
        };

    private static JournalEvent CreateEvent() => new()
    {
        Id = new Guid("01940000-0000-7000-8000-000000000001"),
        Source = "/sales",
        Type = "com.example.sales.order.placed.v1",
        DataContentType = "application/json",
        Data = "{}"u8.ToArray(),
        AuthType = "user",
        AuthId = "user-01",
        OccurredAt = Time,
        RaisedAt = Time,
    };
}
