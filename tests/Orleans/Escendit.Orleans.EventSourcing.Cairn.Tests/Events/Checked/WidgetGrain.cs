// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// The <c>catalog.widget</c> aggregate: a second aggregate type, with an event base of its own.
/// </summary>
[Aggregate("catalog.widget")]
public sealed class WidgetGrain : JournaledAggregate<WidgetState, WidgetEvent>
{
    /// <inheritdoc />
    protected override void Apply(WidgetState state, IJournalEnvelope<WidgetEvent> envelope)
    {
    }
}
