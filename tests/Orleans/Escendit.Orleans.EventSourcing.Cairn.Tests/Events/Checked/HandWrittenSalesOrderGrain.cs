// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// A grain of the <c>sales.order</c> events that writes its own <c>Apply</c>, so it may fold events from any assembly.
/// </summary>
[Aggregate("sales.order-by-hand")]
public sealed class HandWrittenSalesOrderGrain : JournaledAggregate<SalesOrderState, SalesOrderEvent>
{
    /// <inheritdoc />
    protected override void Apply(SalesOrderState state, IJournalEnvelope<SalesOrderEvent> envelope)
    {
    }
}
