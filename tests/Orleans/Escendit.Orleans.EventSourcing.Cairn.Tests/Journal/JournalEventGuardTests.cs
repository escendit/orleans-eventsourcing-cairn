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
