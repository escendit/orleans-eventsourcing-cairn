// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// The upcasters of the <c>sales.order</c> test aggregate. Pure: the stored event in, the next major out.
/// </summary>
public static class SalesOrderUpcasters
{
    /// <summary>
    /// The currency of every order placed before major 2, which had none.
    /// </summary>
    public const string DefaultCurrency = "EUR";

    /// <summary>
    /// Upcasts <c>placed.v1</c> to <c>placed.v2</c>: a v1 order was always in <see cref="DefaultCurrency"/>.
    /// </summary>
    /// <param name="v1">The stored v1 event.</param>
    /// <returns>The v2 event.</returns>
    public static OrderPlaced ToV2(OrderPlacedV1 v1)
    {
        ArgumentNullException.ThrowIfNull(v1);
        return new OrderPlaced(v1.Amount, DefaultCurrency);
    }
}
