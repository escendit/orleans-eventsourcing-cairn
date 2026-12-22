// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A move on the ledger: <c>moved.v4</c>, the current major, which split the memo from its reference.
/// </summary>
/// <param name="Minor">The amount, in minor units.</param>
/// <param name="Memo">The memo.</param>
/// <param name="Unit">The unit of the amount.</param>
/// <param name="Reference">The reference, if any.</param>
[GenerateSerializer]
[Alias("cairn.benchmarks.ledger.moved")]
public sealed record Moved(
    [property: Id(0), JsonPropertyName("minor")] long Minor,
    [property: Id(1), JsonPropertyName("memo")] string Memo,
    [property: Id(2), JsonPropertyName("unit")] string Unit,
    [property: Id(3), JsonPropertyName("reference")] string? Reference = null) : LedgerEvent;
