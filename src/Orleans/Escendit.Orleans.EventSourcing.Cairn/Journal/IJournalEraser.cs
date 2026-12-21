// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// Erases an organization's events from the journal. Cairn provides the operation; when to call it is the
/// application's decision.
/// </summary>
public interface IJournalEraser
{
    /// <summary>
    /// Deletes every event of an organization from every journal table, in one transaction: all of them or none.
    /// </summary>
    /// <remarks>
    /// Stop writing for the organization (deactivate its grains) first: an event appended by a transaction that
    /// commits after the erasure started isn't deleted.
    /// </remarks>
    /// <param name="organization">The organization, such as <c>org-01</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of events deleted.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="organization"/> isn't a valid organization (see <see cref="JournalStreamId"/>).
    /// </exception>
    Task<long> EraseOrganizationAsync(string organization, CancellationToken cancellationToken);
}
