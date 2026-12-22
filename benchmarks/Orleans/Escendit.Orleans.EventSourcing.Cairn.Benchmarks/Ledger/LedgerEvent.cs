// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using global::Orleans;

/// <summary>
/// An event of the <c>bench.ledger</c> aggregate, in its current shape.
/// </summary>
[GenerateSerializer]
[Alias("cairn.benchmarks.ledger.event")]
public abstract record LedgerEvent : IJournalEvent;
