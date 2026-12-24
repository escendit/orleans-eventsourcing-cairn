// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// What a strategy guarantees about the order it relays events in, beyond each stream's version order, from the
/// weakest to the strongest.
/// </summary>
public enum RelayOrdering
{
    /// <summary>
    /// Each stream's version order, and nothing more, such as an outbox read in shards.
    /// </summary>
    PerStream = 0,

    /// <summary>
    /// One stable order within each partition, such as the transaction horizon's, per aggregate type.
    /// </summary>
    PerPartition = 1,

    /// <summary>
    /// Commit order across the whole journal, such as logical replication's.
    /// </summary>
    CommitOrder = 2,
}
