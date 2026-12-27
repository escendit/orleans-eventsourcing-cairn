// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using global::Orleans;
using global::Orleans.Providers;

/// <summary>
/// An order whose state records the metadata of its events. It writes no <c>Apply</c>: the Cairn source generator
/// writes it from the state's <c>Apply</c> methods.
/// </summary>
[Aggregate(StampedOrderRegistration.AggregateType)]
[LogConsistencyProvider(ProviderName = ProviderName)]
public sealed partial class StampedOrderGrain : JournaledAggregate<StampedOrderState, StampedEvent>, IStampedOrderGrain
{
    /// <summary>
    /// The log-consistency provider name the grain uses.
    /// </summary>
    public const string ProviderName = "Journal";

    /// <inheritdoc />
    public Task Place(decimal amount, CancellationToken cancellationToken) =>
        Execute(_ => [new StampedOrderPlaced(amount)]);

    /// <inheritdoc />
    public Task Note(string note, CancellationToken cancellationToken) =>
        Execute(_ => [new StampedOrderNoted(note)]);

    /// <inheritdoc />
    public Task AddLine(string sku, int quantity, CancellationToken cancellationToken) =>
        Execute(_ => [new StampedLineAdded(sku, quantity)]);

    /// <inheritdoc />
    public Task RemoveLine(string sku, CancellationToken cancellationToken) =>
        Execute(_ => [new StampedLineRemoved(sku)]);

    /// <inheritdoc />
    public Task<StampedOrderState> GetView(CancellationToken cancellationToken) => Task.FromResult(State);

    /// <inheritdoc />
    public Task Deactivate(CancellationToken cancellationToken)
    {
        DeactivateOnIdle();
        return Task.CompletedTask;
    }
}
