// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Aggregates;

using System.Buffers.Binary;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;
using Xunit;

/// <summary>
/// Tests the default event id generator: UUIDv7s whose timestamp is the raise time.
/// </summary>
public class UuidV7JournalEventIdGeneratorTests
{
    private static readonly DateTimeOffset RaisedAt = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero)
        .AddMilliseconds(123);

    /// <summary>
    /// The id is a version 7 UUID whose first 48 bits are the raise time in Unix milliseconds.
    /// </summary>
    [Fact]
    public void GivenARaiseTimeWhenGeneratingThenReturnsAUuidV7OfThatTime()
    {
        var id = new UuidV7JournalEventIdGenerator().NewId(RaisedAt);

        Span<byte> bytes = stackalloc byte[16];
        Assert.True(id.TryWriteBytes(bytes, bigEndian: true, out _));
        var milliseconds = (long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16);
        Assert.Equal(7, id.Version);
        Assert.Equal(RaisedAt.ToUnixTimeMilliseconds(), milliseconds);
    }

    /// <summary>
    /// Two ids for the same time differ.
    /// </summary>
    [Fact]
    public void GivenTheSameRaiseTimeWhenGeneratingTwiceThenTheIdsDiffer()
    {
        var generator = new UuidV7JournalEventIdGenerator();

        Assert.NotEqual(generator.NewId(RaisedAt), generator.NewId(RaisedAt));
    }
}
