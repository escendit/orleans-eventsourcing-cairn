// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using global::Orleans;
using global::Orleans.Providers;

/// <summary>
/// The <c>bench.ledger</c> aggregate. Its events are registered by <see cref="LedgerRegistration"/>.
/// </summary>
[Aggregate(LedgerRegistration.AggregateType)]
[LogConsistencyProvider(ProviderName = ProviderName)]
public sealed class LedgerGrain : JournaledAggregate<LedgerState, LedgerEvent>, ILedgerGrain
{
    /// <summary>
    /// The log-consistency provider name the grain uses.
    /// </summary>
    public const string ProviderName = "Journal";

    /// <inheritdoc />
    public Task Post(int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        return Execute(_ => [.. Enumerable.Repeat<LedgerEvent>(new Posted(1, LedgerRegistration.Memo), count)]);
    }

    /// <inheritdoc />
    public Task<int> GetConfirmedVersion(CancellationToken cancellationToken) => Task.FromResult(Version);

    /// <inheritdoc />
    public Task Deactivate(CancellationToken cancellationToken)
    {
        DeactivateOnIdle();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    protected override void Apply(LedgerState state, IJournalEnvelope<LedgerEvent> envelope)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(envelope);
        state.Apply(envelope.Data);
    }
}
