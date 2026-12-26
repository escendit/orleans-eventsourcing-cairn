// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// One relay instance's hold on a partition: while it holds it, no other instance relays the partition, apart from a
/// short overlap when a connection is lost. Disposing it releases the partition.
/// </summary>
public interface IRelayClaim : IAsyncDisposable
{
    /// <summary>
    /// Gets a token that's cancelled when the claim is lost, such as with its connection.
    /// </summary>
    /// <value>The token.</value>
    CancellationToken Lost { get; }

    /// <summary>
    /// Reads the partition's committed events from the last acknowledged position, in the strategy's order, polled
    /// or pushed by the database. It waits while there's nothing to read, and ends only when cancelled or the claim
    /// is lost.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// The batches. A batch is never empty, and has <see cref="RelayBatch.HasMore"/> when the strategy knows more
    /// committed events follow it.
    /// </returns>
    IAsyncEnumerable<RelayBatch> ReadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Records that a batch is published, so it's never read again: saves a checkpoint, deletes outbox rows, or
    /// confirms a log position. Called in order, only after the batch is published. A position behind one already
    /// acknowledged leaves it where it is.
    /// </summary>
    /// <param name="batch">The published batch.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the acknowledgement is stored.</returns>
    Task AcknowledgeAsync(RelayBatch batch, CancellationToken cancellationToken);
}
