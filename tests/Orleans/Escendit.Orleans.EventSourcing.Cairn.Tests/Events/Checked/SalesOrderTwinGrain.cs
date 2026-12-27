// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// A second grain that names the <c>sales.order</c> aggregate type.
/// </summary>
[Aggregate(SalesOrderRegistration.AggregateType)]
public sealed class SalesOrderTwinGrain : JournaledAggregate<SalesOrderState, SalesOrderEvent>
{
    /// <inheritdoc />
    protected override void Apply(SalesOrderState state, IJournalEnvelope<SalesOrderEvent> envelope)
    {
    }
}
