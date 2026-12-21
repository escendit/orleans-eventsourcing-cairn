// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// An order was placed: the current shape of <c>com.example.sales.order.placed</c>, version 2.1. Major 2 added the
/// currency; minor 2.1 added the optional reference.
/// </summary>
/// <param name="Amount">The order's total.</param>
/// <param name="Currency">The ISO 4217 currency of <paramref name="Amount"/>.</param>
/// <param name="Reference">The customer's reference, added in 2.1; <see langword="null"/> in a 2.0 event.</param>
[GenerateSerializer]
[Alias("cairn.testing.sales.order-placed")]
public sealed record OrderPlaced(
    [property: Id(0), JsonPropertyName("amount")] decimal Amount,
    [property: Id(1), JsonPropertyName("currency")] string Currency,
    [property: Id(2), JsonPropertyName("reference")] string? Reference = null) : SalesOrderEvent;
