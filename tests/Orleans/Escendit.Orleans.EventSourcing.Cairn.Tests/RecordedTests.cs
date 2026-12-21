// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using global::Orleans.Serialization;
using global::Orleans.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

/// <summary>
/// Tests that a raised event with its metadata survives the serializers Orleans uses: its own, between silos, and its
/// default grain storage serializer, with which <c>LogStorage</c> keeps the aggregate's log in grain storage.
/// </summary>
public class RecordedTests
{
    private static readonly DateTimeOffset Time = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddTicks(1_234_560);

    private static readonly Recorded<SalesOrderEvent> Sample = new()
    {
        Event = new OrderPlaced(120.50m, "EUR", "po-01"),
        Id = SequentialJournalEventIdGenerator.Id(1),
        Organization = "org-01",
        OccurredAt = Time,
        RaisedAt = Time.AddMicroseconds(1),
        AuthType = "app_user",
        AuthId = "user-01",
        CorrelationId = SequentialJournalEventIdGenerator.Id(2),
        CausationId = SequentialJournalEventIdGenerator.Id(3),
        TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
        TraceState = "vendor=value",
    };

    /// <summary>
    /// Every value of a recorded event round-trips through the Orleans serializer.
    /// </summary>
    [Fact]
    public void GivenARecordedEventWhenRoundTrippingThroughTheOrleansSerializerThenEveryValueIsKept()
    {
        using var services = new ServiceCollection().AddSerializer().BuildServiceProvider();
        var serializer = services.GetRequiredService<Serializer>();

        var copy = serializer.Deserialize<Recorded<SalesOrderEvent>>(serializer.SerializeToArray(Sample));

        AssertSameValues(Sample, copy);
    }

    /// <summary>
    /// Every value of a recorded event round-trips through Orleans' default grain storage serializer, JSON, as the
    /// log does under <c>LogStorage</c>.
    /// </summary>
    [Fact]
    public void GivenARecordedEventWhenRoundTrippingThroughTheJsonGrainStorageSerializerThenEveryValueIsKept()
    {
        var serializer = new JsonGrainStorageSerializer(
            new OrleansJsonSerializer(Options.Create(new OrleansJsonSerializerOptions())));

        var copy = serializer.Deserialize<Recorded<SalesOrderEvent>>(serializer.Serialize(Sample));

        AssertSameValues(Sample, copy);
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

    private static void AssertSameValues(Recorded<SalesOrderEvent> recorded, Recorded<SalesOrderEvent>? copy)
    {
        Assert.NotNull(copy);
        Assert.Equal(recorded.Event, copy.Event);
        Assert.Equal(
            (recorded.Id, recorded.Organization, recorded.OccurredAt, recorded.RaisedAt, recorded.AuthType, recorded.AuthId),
            (copy.Id, copy.Organization, copy.OccurredAt, copy.RaisedAt, copy.AuthType, copy.AuthId));
        Assert.Equal(
            (recorded.CorrelationId, recorded.CausationId, recorded.TraceParent, recorded.TraceState),
            (copy.CorrelationId, copy.CausationId, copy.TraceParent, copy.TraceState));
    }
}
