// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.TransactionHorizon;

using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Where a batch ends in its journal table: the <c>(transaction_id, position)</c> of its last event, the order the
/// transaction horizon reads in.
/// </summary>
/// <param name="transactionId">The last event's <c>transaction_id</c>.</param>
/// <param name="position">The last event's <c>position</c>.</param>
internal sealed class TransactionHorizonPosition(ulong transactionId, long position) : RelayPosition
{
    /// <summary>
    /// The position before every event: no row has transaction id 0.
    /// </summary>
    public static readonly TransactionHorizonPosition Start = new(0, 0);

    /// <summary>
    /// Gets the last event's <c>transaction_id</c>.
    /// </summary>
    /// <value>The transaction id, an <c>xid8</c>.</value>
    public ulong TransactionId { get; } = transactionId;

    /// <summary>
    /// Gets the last event's <c>position</c>.
    /// </summary>
    /// <value>The position.</value>
    public long Position { get; } = position;
}
