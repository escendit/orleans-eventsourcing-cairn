// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;

/// <summary>
/// A move on the ledger as major 3 stored it: <c>moved.v3</c>, which counted the amount in minor units.
/// </summary>
/// <param name="Minor">The amount, in minor units.</param>
/// <param name="Memo">The memo.</param>
/// <param name="Unit">The unit of the amount.</param>
public sealed record MovedV3(
    [property: JsonPropertyName("minor")] long Minor,
    [property: JsonPropertyName("memo")] string Memo,
    [property: JsonPropertyName("unit")] string Unit) : IJournalEvent;
