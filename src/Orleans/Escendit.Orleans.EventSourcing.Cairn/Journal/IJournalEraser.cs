// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Erases an organization's events from the journal, with the snapshots derived from them. Cairn provides the
/// operation; when to call it is the application's decision.
/// </summary>
public interface IJournalEraser
{
    /// <summary>
    /// Deletes every event of an organization from every journal table, and every snapshot of it from every
    /// snapshot table, in one transaction: all of them or none.
    /// </summary>
    /// <remarks>
    /// Stop writing for the organization (deactivate its grains) first: an event appended, or a snapshot written, by
    /// a transaction that commits after the erasure started isn't deleted.
    /// </remarks>
    /// <param name="organization">The organization, such as <c>org-01</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of events deleted, not counting snapshots.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="organization"/> isn't a valid organization (see <see cref="JournalStreamId"/>).
    /// </exception>
    Task<long> EraseOrganizationAsync(string organization, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes every event of an organization from the journal tables of the listed aggregate types only, and every
    /// snapshot of it from their snapshot tables, in one transaction: all of them or none. Each aggregate type is
    /// erased as a whole, every stream of the organization in it; a single stream is never erased on its own.
    /// </summary>
    /// <remarks>
    /// Stop writing for the organization in those aggregate types (deactivate their grains) first: an event appended,
    /// or a snapshot written, by a transaction that commits after the erasure started isn't deleted. An aggregate type
    /// listed more than once is erased once.
    /// </remarks>
    /// <param name="organization">The organization, such as <c>org-01</c>.</param>
    /// <param name="aggregateTypes">The aggregate types to erase it from, such as <c>sales.order</c>; at least one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of events deleted, not counting snapshots.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="aggregateTypes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="organization"/> isn't a valid organization (see <see cref="JournalStreamId"/>), or
    /// <paramref name="aggregateTypes"/> is empty or holds an aggregate type that's <see langword="null"/>, blank, or
    /// invalid.
    /// </exception>
    Task<long> EraseOrganizationAsync(
        string organization,
        IReadOnlyCollection<string> aggregateTypes,
        CancellationToken cancellationToken);
}
