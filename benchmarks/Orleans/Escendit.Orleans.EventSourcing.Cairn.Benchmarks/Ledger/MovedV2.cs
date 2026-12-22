// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;

/// <summary>
/// A move on the ledger as major 2 stored it: <c>moved.v2</c>, which added the unit.
/// </summary>
/// <param name="Amount">The amount.</param>
/// <param name="Memo">The memo.</param>
/// <param name="Unit">The unit of the amount.</param>
public sealed record MovedV2(
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("memo")] string Memo,
    [property: JsonPropertyName("unit")] string Unit) : IJournalEvent;
