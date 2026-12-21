// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

/// <summary>
/// A clock that returns the time it's set to, so tests never read the wall clock.
/// </summary>
/// <param name="now">The time it returns until it's set again.</param>
public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    /// <summary>
    /// Gets or sets the time the clock returns.
    /// </summary>
    /// <value>The time.</value>
    public DateTimeOffset Now { get; set; } = now;

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow() => Now;
}
