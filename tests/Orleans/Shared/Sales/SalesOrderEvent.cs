// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using global::Orleans;

/// <summary>
/// An event of the <c>sales.order</c> test aggregate, in its current major.
/// </summary>
/// <remarks>
/// Older majors, such as <see cref="OrderPlacedV1"/>, don't derive from it: they're never raised, only read and
/// upcast, so they implement <see cref="IJournalEvent"/> on their own.
/// </remarks>
[GenerateSerializer]
[Alias("cairn.testing.sales.order-event")]
public abstract record SalesOrderEvent : IJournalEvent;
