// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// The state of the conflict probe account.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.state")]
public sealed class ConflictProbeState
{
    /// <summary>
    /// Gets or sets the balance. The account's rule is that a command never takes it below zero.
    /// </summary>
    /// <value>The balance.</value>
    [Id(0)]
    public int Balance { get; set; }

    /// <summary>
    /// Folds an event into the state.
    /// </summary>
    /// <param name="event">The event.</param>
    public void Apply(ConflictProbeEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        Balance += @event switch
        {
            Deposited deposited => deposited.Amount,
            Withdrawn withdrawn => -withdrawn.Amount,
            _ => throw new ArgumentOutOfRangeException(nameof(@event), @event.GetType(), "Unknown event type."),
        };
    }
}
