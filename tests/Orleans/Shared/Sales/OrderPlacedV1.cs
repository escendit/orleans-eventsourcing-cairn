// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;

/// <summary>
/// An order was placed: major 1 of <c>com.example.sales.order.placed</c>, which had no currency. Only read and upcast
/// to <see cref="OrderPlaced"/>, never raised.
/// </summary>
/// <param name="Amount">The order's total.</param>
public sealed record OrderPlacedV1([property: JsonPropertyName("amount")] decimal Amount) : IJournalEvent;
