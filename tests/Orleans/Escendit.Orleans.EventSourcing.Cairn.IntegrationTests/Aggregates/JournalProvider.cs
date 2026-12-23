// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

/// <summary>
/// The log-consistency provider a test registers under the aggregate's provider name.
/// </summary>
public enum JournalProvider
{
    /// <summary>
    /// <c>CustomStorage</c>: the aggregate reads from and appends to the journal.
    /// </summary>
    CustomStorage,

    /// <summary>
    /// <c>LogStorage</c>: Orleans keeps the aggregate's log in grain storage, in memory here.
    /// </summary>
    LogStorage,

    /// <summary>
    /// <c>CustomStorage</c> with snapshots on: the aggregate reads its snapshot and the events after it, and takes
    /// snapshots every few events.
    /// </summary>
    CustomStorageWithSnapshots,
}
