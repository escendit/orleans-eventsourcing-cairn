// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using global::Orleans;

/// <summary>
/// An order whose state records the metadata of its events.
/// </summary>
[Alias("cairn.testing.stamps.order-grain")]
public interface IStampedOrderGrain : IGrainWithStringKey
{
    /// <summary>
    /// Places the order.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the order is placed.</returns>
    [Alias("place")]
    Task Place(decimal amount, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a note to the order.
    /// </summary>
    /// <param name="note">The note.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the note is added.</returns>
    [Alias("note")]
    Task Note(string note, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a line to the order.
    /// </summary>
    /// <param name="sku">The stock-keeping unit.</param>
    /// <param name="quantity">The quantity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the line is added.</returns>
    [Alias("add-line")]
    Task AddLine(string sku, int quantity, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a line from the order.
    /// </summary>
    /// <param name="sku">The stock-keeping unit.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the line is removed.</returns>
    [Alias("remove-line")]
    Task RemoveLine(string sku, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the order's confirmed state.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A copy of the state.</returns>
    [Alias("get-view")]
    Task<StampedOrderState> GetView(CancellationToken cancellationToken);

    /// <summary>
    /// Deactivates the grain once this call completes, so the next call activates it again and reads it back.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the deactivation is requested.</returns>
    [Alias("deactivate")]
    Task Deactivate(CancellationToken cancellationToken);
}
