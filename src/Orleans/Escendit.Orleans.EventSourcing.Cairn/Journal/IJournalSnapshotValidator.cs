// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Checks, when the silo starts, that the snapshot store can serve the aggregate types this build takes snapshots of:
/// their snapshot tables, their columns, and the rights of the role the store connects as.
/// </summary>
/// <remarks>
/// A validator only reads, and only reports what it finds: the silo decides what stops it and what it logs. A
/// snapshot store registers one next to its <see cref="IJournalSnapshotStore"/>. An aggregate type with snapshots on,
/// under <c>CustomStorage</c>, needs both: without either, the silo doesn't start.
/// </remarks>
public interface IJournalSnapshotValidator
{
    /// <summary>
    /// Checks the snapshot store for the aggregate types.
    /// </summary>
    /// <param name="aggregateTypes">The aggregate types this build takes snapshots of, such as <c>sales.order</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was found wrong, in no particular severity; none when the store can serve them all.</returns>
    /// <exception cref="ArgumentException">An aggregate type gives no valid table name.</exception>
    /// <exception cref="JournalUnavailableException">
    /// The store can't be reached right now, so trying again later may succeed. Every other exception means it won't.
    /// </exception>
    Task<IReadOnlyList<JournalValidationFinding>> ValidateSnapshotsAsync(
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken);
}
