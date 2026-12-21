// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A line was added to an order: <c>com.example.sales.order.line-added</c>, version 1.0.
/// </summary>
/// <param name="Sku">The article.</param>
/// <param name="Quantity">How many.</param>
[GenerateSerializer]
[Alias("cairn.testing.sales.order-line-added")]
public sealed record OrderLineAdded(
    [property: Id(0), JsonPropertyName("sku")] string Sku,
    [property: Id(1), JsonPropertyName("quantity")] int Quantity) : SalesOrderEvent;
