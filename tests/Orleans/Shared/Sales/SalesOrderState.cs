// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// The state of the <c>sales.order</c> test aggregate.
/// </summary>
[GenerateSerializer]
[Alias("cairn.testing.sales.order-state")]
public sealed class SalesOrderState
{
    /// <summary>
    /// Gets or sets a value indicating whether the order was placed.
    /// </summary>
    /// <value><see langword="true"/> once placed.</value>
    [Id(0)]
    [JsonPropertyName("placed")]
    public bool Placed { get; set; }

    /// <summary>
    /// Gets or sets the order's total.
    /// </summary>
    /// <value>The total.</value>
    [Id(1)]
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>
    /// Gets or sets the currency of <see cref="Amount"/>.
    /// </summary>
    /// <value>The currency, or <see langword="null"/> before the order is placed.</value>
    [Id(2)]
    [JsonPropertyName("currency")]
    public string? Currency { get; set; }

    /// <summary>
    /// Gets or sets the customer's reference.
    /// </summary>
    /// <value>The reference, or <see langword="null"/>.</value>
    [Id(3)]
    [JsonPropertyName("reference")]
    public string? Reference { get; set; }

    /// <summary>
    /// Gets or sets the number of articles on the order's lines.
    /// </summary>
    /// <value>The sum of the lines' quantities.</value>
    [Id(4)]
    [JsonPropertyName("quantity")]
    public int Quantity { get; set; }

    /// <summary>
    /// Folds an event into the state. Pure and total: it never throws for a current-major event.
    /// </summary>
    /// <param name="event">The event.</param>
    public void Apply(SalesOrderEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        switch (@event)
        {
            case OrderPlaced placed:
                Placed = true;
                Amount = placed.Amount;
                Currency = placed.Currency;
                Reference = placed.Reference;
                break;
            case OrderLineAdded line:
                Quantity += line.Quantity;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(@event), @event.GetType(), "Unknown event type.");
        }
    }
}
