// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using global::Orleans;

/// <summary>
/// The <c>bench.ledger</c> aggregate, keyed <c>&lt;organization&gt;/&lt;aggregate-id&gt;</c>.
/// </summary>
[Alias("cairn.benchmarks.ledger.grain")]
public interface ILedgerGrain : IGrainWithStringKey
{
    /// <summary>
    /// Posts <paramref name="count"/> events in one command: one conditional raise, and one append.
    /// </summary>
    /// <param name="count">The number of events.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the events are stored.</returns>
    [Alias("post")]
    Task Post(int count, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the aggregate's confirmed version.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The version.</returns>
    [Alias("get-confirmed-version")]
    Task<int> GetConfirmedVersion(CancellationToken cancellationToken);

    /// <summary>
    /// Deactivates the grain once this call completes, so the next call activates it again and reads its journal.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the deactivation is requested.</returns>
    [Alias("deactivate")]
    Task Deactivate(CancellationToken cancellationToken);
}
