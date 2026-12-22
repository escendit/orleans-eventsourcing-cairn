// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// An amount posted to the ledger: <c>posted.v1</c>, the current and only major, so it's read without upcasting.
/// </summary>
/// <param name="Amount">The amount.</param>
/// <param name="Memo">The memo.</param>
[GenerateSerializer]
[Alias("cairn.benchmarks.ledger.posted")]
public sealed record Posted(
    [property: Id(0), JsonPropertyName("amount")] long Amount,
    [property: Id(1), JsonPropertyName("memo")] string Memo) : LedgerEvent;
