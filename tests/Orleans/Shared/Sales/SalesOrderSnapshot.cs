// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using global::Orleans;

/// <summary>
/// The <c>sales.order</c> test aggregate's confirmed state, at a version.
/// </summary>
/// <param name="Version">The version: the number of events stored.</param>
/// <param name="Placed">Whether the order was placed.</param>
/// <param name="Amount">The amount.</param>
/// <param name="Currency">The currency.</param>
/// <param name="Quantity">The total quantity of the lines.</param>
[GenerateSerializer]
[Alias("cairn.testing.sales.order-snapshot")]
public sealed record SalesOrderSnapshot(
    [property: Id(0)] int Version,
    [property: Id(1)] bool Placed,
    [property: Id(2)] decimal Amount,
    [property: Id(3)] string? Currency,
    [property: Id(4)] int Quantity);
