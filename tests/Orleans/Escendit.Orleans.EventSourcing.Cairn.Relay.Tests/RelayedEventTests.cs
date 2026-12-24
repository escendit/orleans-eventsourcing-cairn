// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;
using global::Orleans.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

/// <summary>
/// Tests that a relayed event is a CloudEvent of version 1.0, and that Orleans serializes it, so it can be a stream
/// item as it is.
/// </summary>
public class RelayedEventTests
{
    /// <summary>
    /// A relayed event's <c>specversion</c> is <c>1.0</c>.
    /// </summary>
    [Fact]
    public void GivenRelayedEventWhenReadingItsSpecVersionThenItIsOnePointZero()
    {
        Assert.Equal("1.0", TestEvents.Create(1).SpecVersion);
    }

    /// <summary>
    /// Orleans' serializer copies every attribute, the stored data byte for byte included.
    /// </summary>
    [Fact]
    public void GivenRelayedEventWhenRoundTrippingThroughOrleansThenEveryAttributeIsKept()
    {
        using var services = new ServiceCollection().AddSerializer().BuildServiceProvider();
        var serializer = services.GetRequiredService<Serializer>();
        var original = TestEvents.Create(1) with
        {
            PartitionKey = "org-01/sales/order/order-01",
            CorrelationId = new Guid(2, 0, 0, new byte[8]),
            CausationId = new Guid(3, 0, 0, new byte[8]),
            TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
            TraceState = "vendor=value",
        };

        var copy = serializer.Deserialize<RelayedEvent>(serializer.SerializeToArray(original));

        Assert.NotNull(copy);
        Assert.Equal(original.Data!.Value.ToArray(), copy.Data!.Value.ToArray());
        Assert.Equal(original with { Data = null }, copy with { Data = null });
    }
}
