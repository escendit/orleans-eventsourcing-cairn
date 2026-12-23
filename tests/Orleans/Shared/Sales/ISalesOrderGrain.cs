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

    /// <summary>
    /// Places the order. Rejected when it's placed already.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <param name="currency">The currency.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the order is placed.</returns>
    /// <exception cref="InvalidOperationException">The order is placed already.</exception>
    [Alias("place")]
    Task Place(decimal amount, string currency, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a line to the order. Rejected until the order is placed.
    /// </summary>
    /// <param name="sku">The stock-keeping unit.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the line is added.</returns>
    /// <exception cref="InvalidOperationException">The order isn't placed.</exception>
    [Alias("add-line")]
    Task AddLine(string sku, int quantity, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the order's confirmed state and version.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The view.</returns>
    [Alias("get-view")]
    Task<SalesOrderView> GetView(CancellationToken cancellationToken);

    /// <summary>
    /// Deactivates the grain once this call completes, so the next call activates it again and replays its events.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the deactivation is requested.</returns>
    [Alias("deactivate")]
    Task Deactivate(CancellationToken cancellationToken);

    /// <summary>
    /// Takes a snapshot of the order now, where snapshots apply; elsewhere, does nothing.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the snapshot is written, or when there's none to write.</returns>
    [Alias("take-snapshot")]
    Task TakeSnapshot(CancellationToken cancellationToken);
}
