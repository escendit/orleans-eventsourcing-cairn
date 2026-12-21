// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using global::Orleans.EventSourcing;
using global::Orleans.Providers;

/// <summary>
/// The <c>sales.order</c> test aggregate. Its events are registered by <see cref="SalesOrderRegistration"/>.
/// </summary>
[Aggregate(SalesOrderRegistration.AggregateType)]
[LogConsistencyProvider(ProviderName = ProviderName)]
public sealed class SalesOrderGrain : JournaledGrain<SalesOrderState, SalesOrderEvent>, ISalesOrderGrain
{
    /// <summary>
    /// The log-consistency provider name the grain uses.
    /// </summary>
    public const string ProviderName = "Journal";

    /// <inheritdoc />
    public Task<bool> IsPlaced(CancellationToken cancellationToken) => Task.FromResult(State.Placed);
}
