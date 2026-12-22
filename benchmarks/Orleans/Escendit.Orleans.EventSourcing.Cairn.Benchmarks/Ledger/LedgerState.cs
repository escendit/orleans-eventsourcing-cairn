// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using global::Orleans;

/// <summary>
/// The state of the <c>bench.ledger</c> aggregate: a fold cheap enough that the benchmarks measure Cairn, not it.
/// </summary>
[GenerateSerializer]
[Alias("cairn.benchmarks.ledger.state")]
public sealed class LedgerState
{
    /// <summary>
    /// Gets or sets the number of events folded.
    /// </summary>
    /// <value>The number of events.</value>
    [Id(0)]
    public int Count { get; set; }

    /// <summary>
    /// Gets or sets the sum of the events' amounts.
    /// </summary>
    /// <value>The sum.</value>
    [Id(1)]
    public long Total { get; set; }

    /// <summary>
    /// Folds an event into the state.
    /// </summary>
    /// <param name="event">The event.</param>
    public void Apply(LedgerEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        Count++;
        Total += @event switch
        {
            Posted posted => posted.Amount,
            Noted noted => noted.Amount,
            Moved moved => moved.Minor,
            _ => throw new ArgumentOutOfRangeException(nameof(@event), @event.GetType(), "Unknown event type."),
        };
    }
}
