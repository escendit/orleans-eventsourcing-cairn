// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// A writer on a shared account stream. The key is <c>&lt;aggregate-id&gt;/&lt;writer&gt;</c>: grains with the same
/// aggregate id and different writers are two writers on one stream.
/// </summary>
[Alias("cairn.testing.conflicts.IConflictProbeGrain")]
public interface IConflictProbeGrain : IGrainWithStringKey
{
    /// <summary>
    /// Reads the stream (<c>RefreshNow</c>) and returns the grain's view.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    [Alias("Load")]
    Task<ConflictProbeReport> Load(CancellationToken cancellationToken);

    /// <summary>
    /// Withdraws <paramref name="amount"/> if the balance allows it, raising one <see cref="Withdrawn"/> event.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <param name="eventId">The ID of the event to raise.</param>
    /// <param name="mode">How to raise the event.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    [Alias("Withdraw")]
    Task<WithdrawalResult> Withdraw(int amount, string eventId, RaiseMode mode, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the grain's view and what it recorded, without reading the stream.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The report.</returns>
    [Alias("GetReport")]
    Task<ConflictProbeReport> GetReport(CancellationToken cancellationToken);
}
