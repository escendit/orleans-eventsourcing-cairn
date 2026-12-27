// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using global::Orleans;

/// <summary>
/// The event base type of <c>sales.stamped_order</c>: an order whose state records the metadata of its events, over a
/// hierarchy of three levels.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.stamps.event")]
public abstract record StampedEvent : IJournalEvent;
