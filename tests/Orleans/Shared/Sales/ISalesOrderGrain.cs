// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using global::Orleans;

/// <summary>
/// The <c>sales.order</c> test aggregate, keyed <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>.
/// </summary>
[Alias("cairn.testing.sales.order-grain")]
public interface ISalesOrderGrain : IGrainWithStringKey
{
    /// <summary>
    /// Gets whether the order was placed.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> once the order was placed.</returns>
    [Alias("is-placed")]
    Task<bool> IsPlaced(CancellationToken cancellationToken);
}
