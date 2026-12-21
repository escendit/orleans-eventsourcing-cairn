// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// The outcome of a withdrawal command.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.withdrawal-outcome")]
public enum WithdrawalOutcome
{
    /// <summary>
    /// The command raised its event, and it was confirmed.
    /// </summary>
    Accepted,

    /// <summary>
    /// The command refused: the balance would go below zero.
    /// </summary>
    Rejected,
}
