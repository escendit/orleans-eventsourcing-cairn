// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

/// <summary>
/// A clock whose timestamp moves on by a fixed step each time it's read, so the time between two reads, such as an
/// operation's start and its end, is always one step.
/// </summary>
/// <param name="step">How far the timestamp moves on per read.</param>
internal sealed class SteppingTimeProvider(TimeSpan step) : TimeProvider
{
    private long _timestamp;

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override long GetTimestamp() => Interlocked.Add(ref _timestamp, step.Ticks);
}
