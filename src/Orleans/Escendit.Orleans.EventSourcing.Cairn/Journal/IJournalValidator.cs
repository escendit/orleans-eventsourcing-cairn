// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Checks, when the silo starts, that the journal can serve the aggregate types this build registers: their tables,
/// their columns, the schema version, and the rights of the role the store connects as.
/// </summary>
/// <remarks>
/// A validator only reads, and only reports what it finds: the silo decides what stops it and what it logs. A store
/// that has a validator registers it next to its <see cref="IJournalStore"/>; without one, the silo skips the
/// database checks.
/// </remarks>
public interface IJournalValidator
{
    /// <summary>
    /// Checks the journal for the aggregate types.
    /// </summary>
    /// <param name="aggregateTypes">The aggregate types this build registers, such as <c>sales.order</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was found wrong, in no particular severity; none when the journal can serve them all.</returns>
    /// <exception cref="ArgumentException">An aggregate type gives no valid journal table name.</exception>
    /// <exception cref="JournalUnavailableException">
    /// The journal can't be reached right now, so trying again later may succeed. Every other exception means it
    /// won't.
    /// </exception>
    Task<IReadOnlyList<JournalValidationFinding>> ValidateAsync(
        IReadOnlyList<string> aggregateTypes,
        CancellationToken cancellationToken);
}
