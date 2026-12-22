// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A note on the ledger: <c>noted.v2</c>, the current major, which added the unit.
/// </summary>
/// <param name="Amount">The amount.</param>
/// <param name="Memo">The memo.</param>
/// <param name="Unit">The unit of the amount.</param>
[GenerateSerializer]
[Alias("cairn.benchmarks.ledger.noted")]
public sealed record Noted(
    [property: Id(0), JsonPropertyName("amount")] long Amount,
    [property: Id(1), JsonPropertyName("memo")] string Memo,
    [property: Id(2), JsonPropertyName("unit")] string Unit) : LedgerEvent;
