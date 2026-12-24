// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// A fake's position: the number of the last event in the batch.
/// </summary>
/// <param name="number">The number.</param>
public sealed class NumberedPosition(int number) : RelayPosition
{
    /// <summary>
    /// Gets the number of the last event in the batch.
    /// </summary>
    /// <value>The number.</value>
    public int Number { get; } = number;
}
