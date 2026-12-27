// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;
using global::Orleans.Serialization;
using global::Orleans.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests the envelopes of an aggregate's log: how they round-trip, as the log does, and how they narrow.
/// </summary>
public class JournalEnvelopeTests
{
    private static readonly DateTimeOffset Time = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private static readonly JournalEnvelope<OrderPlaced> Sample = new()
    {
        Data = new OrderPlaced(120.50m, "EUR", "po-01"),
        Id = SequentialJournalEventIdGenerator.Id(1),
        Organization = "org-01",
        Source = "/sales/import",
        OccurredAt = Time,
        RaisedAt = Time.AddMicroseconds(1),
        AuthType = "app_user",
        AuthId = "user-01",
        CorrelationId = SequentialJournalEventIdGenerator.Id(2),
        CausationId = SequentialJournalEventIdGenerator.Id(3),
        TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
        TraceState = "vendor=value",
    };

    // A log as Orleans keeps it: entries of the event base type, each of its event's exact type, one of them two
    // levels below the base.
    private static readonly List<IJournalEnvelope<StampedEvent>> Log =
    [
        Envelope(new StampedOrderPlaced(80.00m), 1),
        Envelope(new StampedLineAdded("sku-1", 2), 2),
        Envelope(new StampedOrderNoted("gift"), 3),
    ];

    /// <summary>
    /// Every value of an envelope round-trips through the Orleans serializer.
    /// </summary>
    [Fact]
    public void GivenAnEnvelopeWhenRoundTrippingThroughTheOrleansSerializerThenEveryValueIsKept()
    {
        using var services = new ServiceCollection().AddSerializer().BuildServiceProvider();
        var serializer = services.GetRequiredService<Serializer>();

        var copy = serializer.Deserialize<JournalEnvelope<OrderPlaced>>(serializer.SerializeToArray(Sample));

        AssertSameValues(Sample, copy);
    }

    /// <summary>
    /// Every value of an envelope round-trips through Orleans' default grain storage serializer, JSON, as the log does
    /// under <c>LogStorage</c>.
    /// </summary>
    [Fact]
    public void GivenAnEnvelopeWhenRoundTrippingThroughTheJsonGrainStorageSerializerThenEveryValueIsKept()
    {
        var serializer = JsonSerializer();

        var copy = serializer.Deserialize<JournalEnvelope<OrderPlaced>>(serializer.Serialize(Sample));

        AssertSameValues(Sample, copy);
    }

    /// <summary>
    /// A log of envelopes of different event types round-trips through the Orleans serializer with each envelope's
    /// exact type, so it still matches an envelope of its event's type, and of a middle level of the hierarchy.
    /// </summary>
    [Fact]
    public void GivenAMixedLogWhenRoundTrippingThroughTheOrleansSerializerThenEachEnvelopeKeepsItsType()
    {
        using var services = new ServiceCollection().AddSerializer().BuildServiceProvider();
        var serializer = services.GetRequiredService<Serializer>();

        var copy = serializer.Deserialize<List<IJournalEnvelope<StampedEvent>>>(serializer.SerializeToArray(Log));

        AssertSameLog(copy);
    }

    /// <summary>
    /// A log of envelopes of different event types round-trips through Orleans' default grain storage serializer, as
    /// the log does under <c>LogStorage</c>, with each envelope's exact type.
    /// </summary>
    [Fact]
    public void GivenAMixedLogWhenRoundTrippingThroughTheJsonGrainStorageSerializerThenEachEnvelopeKeepsItsType()
    {
        var serializer = JsonSerializer();

        var copy = serializer.Deserialize<List<IJournalEnvelope<StampedEvent>>>(serializer.Serialize(Log));

        AssertSameLog(copy);
    }

    /// <summary>
    /// An envelope of its event's exact type narrows to itself: nothing is copied.
    /// </summary>
    [Fact]
    public void GivenAnEnvelopeOfTheEventsTypeWhenNarrowingThenReturnsTheSameEnvelope()
    {
        IJournalEnvelope<SalesOrderEvent> envelope = Sample;

        var narrow = JournalEnvelope.Narrow<OrderPlaced, SalesOrderEvent>(envelope);

        Assert.Same(Sample, narrow);
    }

    /// <summary>
    /// An envelope built by hand with a wider type narrows to a copy of the event's type, with every value.
    /// </summary>
    [Fact]
    public void GivenAWiderEnvelopeWhenNarrowingThenReturnsACopyOfTheEventsType()
    {
        var wide = new JournalEnvelope<SalesOrderEvent>
        {
            Data = Sample.Data,
            Id = Sample.Id,
            Organization = Sample.Organization,
            Source = Sample.Source,
            OccurredAt = Sample.OccurredAt,
            RaisedAt = Sample.RaisedAt,
            AuthType = Sample.AuthType,
            AuthId = Sample.AuthId,
            CorrelationId = Sample.CorrelationId,
            CausationId = Sample.CausationId,
            TraceParent = Sample.TraceParent,
            TraceState = Sample.TraceState,
        };

        var narrow = JournalEnvelope.Narrow<OrderPlaced, SalesOrderEvent>(wide);

        AssertSameValues(Sample, Assert.IsType<JournalEnvelope<OrderPlaced>>(narrow));
    }

    /// <summary>
    /// An envelope whose event isn't of the narrower type doesn't narrow.
    /// </summary>
    [Fact]
    public void GivenAnEnvelopeOfAnotherEventWhenNarrowingThenThrows()
    {
        IJournalEnvelope<SalesOrderEvent> envelope = Sample;

        Assert.Throws<ArgumentException>(() => JournalEnvelope.Narrow<OrderLineAdded, SalesOrderEvent>(envelope));
    }

    /// <summary>
    /// The conflict exception reaches a caller on another silo or client with its attempts and message.
    /// </summary>
    [Fact]
    public void GivenAConflictExceptionWhenRoundTrippingThroughTheOrleansSerializerThenItsAttemptsAreKept()
    {
        using var services = new ServiceCollection().AddSerializer().BuildServiceProvider();
        var serializer = services.GetRequiredService<Serializer>();
        var exception = new AggregateConflictException(3);

        var copy = serializer.Deserialize<Exception>(serializer.SerializeToArray<Exception>(exception));

        var conflict = Assert.IsType<AggregateConflictException>(copy);
        Assert.Equal((3, exception.Message), (conflict.Attempts, conflict.Message));
    }

    private static JsonGrainStorageSerializer JsonSerializer() =>
        new(new OrleansJsonSerializer(Options.Create(new OrleansJsonSerializerOptions())));

    private static JournalEnvelope<TEvent> Envelope<TEvent>(TEvent @event, int id)
        where TEvent : StampedEvent =>
        new()
        {
            Data = @event,
            Id = SequentialJournalEventIdGenerator.Id(id),
            Organization = "org-01",
            Source = "/sales/order-service",
            OccurredAt = Time,
            RaisedAt = Time,
            AuthType = "app_user",
            AuthId = "user-01",
        };

    private static void AssertSameLog(List<IJournalEnvelope<StampedEvent>>? copy)
    {
        Assert.NotNull(copy);
        Assert.Collection(
            copy,
            placed => Assert.Equal(new StampedOrderPlaced(80.00m), Assert.IsType<JournalEnvelope<StampedOrderPlaced>>(placed).Data),
            line =>
            {
                Assert.Equal(new StampedLineAdded("sku-1", 2), Assert.IsType<JournalEnvelope<StampedLineAdded>>(line).Data);
                Assert.IsType<IJournalEnvelope<StampedLineEvent>>(line, exactMatch: false);
            },
            noted => Assert.Equal(new StampedOrderNoted("gift"), Assert.IsType<JournalEnvelope<StampedOrderNoted>>(noted).Data));
        Assert.Equal(Log.Select(Stamp.Of), copy.Select(Stamp.Of));
    }

    private static void AssertSameValues(JournalEnvelope<OrderPlaced> envelope, JournalEnvelope<OrderPlaced>? copy)
    {
        Assert.NotNull(copy);
        Assert.Equal(envelope.Data, copy.Data);
        Assert.Equal(
            (envelope.Id, envelope.Organization, envelope.Source, envelope.OccurredAt, envelope.RaisedAt),
            (copy.Id, copy.Organization, copy.Source, copy.OccurredAt, copy.RaisedAt));
        Assert.Equal(
            (envelope.AuthType, envelope.AuthId, envelope.CorrelationId, envelope.CausationId),
            (copy.AuthType, copy.AuthId, copy.CorrelationId, copy.CausationId));
        Assert.Equal((envelope.TraceParent, envelope.TraceState), (copy.TraceParent, copy.TraceState));
    }
}
