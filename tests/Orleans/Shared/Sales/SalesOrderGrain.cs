// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using global::Orleans;
using global::Orleans.Providers;

/// <summary>
/// The <c>sales.order</c> test aggregate. Its events are registered by <see cref="SalesOrderRegistration"/>.
/// </summary>
[Aggregate(SalesOrderRegistration.AggregateType)]
[LogConsistencyProvider(ProviderName = ProviderName)]
public sealed class SalesOrderGrain : JournaledAggregate<SalesOrderState, SalesOrderEvent>, ISalesOrderGrain
{
    /// <summary>
    /// The log-consistency provider name the grain uses.
    /// </summary>
    public const string ProviderName = "Journal";

    /// <summary>
    /// The message of the rejection when the order is placed already.
    /// </summary>
    public const string AlreadyPlaced = "The order is placed already.";

    /// <summary>
    /// The message of the rejection when the order isn't placed yet.
    /// </summary>
    public const string NotPlaced = "The order isn't placed yet.";

    /// <inheritdoc />
    public Task<bool> IsPlaced(CancellationToken cancellationToken) => Task.FromResult(State.Placed);

    /// <inheritdoc />
    public Task Place(decimal amount, string currency, CancellationToken cancellationToken) =>
        Execute(state => state.Placed
            ? throw new InvalidOperationException(AlreadyPlaced)
            : [new OrderPlaced(amount, currency)]);

    /// <inheritdoc />
    public Task AddLine(string sku, int quantity, CancellationToken cancellationToken) =>
        Execute(state => state.Placed
            ? [new OrderLineAdded(sku, quantity)]
            : throw new InvalidOperationException(NotPlaced));

    /// <inheritdoc />
    public Task<SalesOrderView> GetView(CancellationToken cancellationToken) =>
        Task.FromResult(new SalesOrderView(Version, State.Placed, State.Amount, State.Currency, State.Quantity));

    /// <inheritdoc />
    public Task Deactivate(CancellationToken cancellationToken)
    {
        DeactivateOnIdle();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task TakeSnapshot(CancellationToken cancellationToken) => TakeSnapshot();

    /// <inheritdoc />
    protected override void Apply(SalesOrderState state, IJournalEnvelope<SalesOrderEvent> envelope)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(envelope);
        state.Apply(envelope.Data);
    }
}
