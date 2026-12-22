// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// One step of <see cref="SalesOrderScenario"/>: the call, its outcome, and the order's snapshot after it.
/// </summary>
/// <param name="Call">The call, such as <c>AddLine(sku-1, 2)</c>.</param>
/// <param name="Outcome">Whether the call returned or the command refused.</param>
/// <param name="Rejection">The refusal's message, or <see langword="null"/> when the call returned.</param>
/// <param name="Snapshot">The order's snapshot after the call.</param>
public sealed record SalesOrderStep(
    string Call,
    SalesOrderStepOutcome Outcome,
    string? Rejection,
    SalesOrderSnapshot Snapshot);
