// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;

/// <summary>
/// A note on the ledger as major 1 stored it: <c>noted.v1</c>, one step from the current major.
/// </summary>
/// <param name="Amount">The amount.</param>
/// <param name="Memo">The memo.</param>
public sealed record NotedV1(
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("memo")] string Memo) : IJournalEvent;
