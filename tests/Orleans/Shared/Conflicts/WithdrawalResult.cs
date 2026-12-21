// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// The result of a withdrawal command.
/// </summary>
/// <param name="Outcome">Whether the command was accepted or rejected.</param>
/// <param name="Attempts">How many times the command's decision ran.</param>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.withdrawal-result")]
public sealed record WithdrawalResult([property: Id(0)] WithdrawalOutcome Outcome, [property: Id(1)] int Attempts);
