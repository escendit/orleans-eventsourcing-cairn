// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// The <c>catalog.gadget</c> aggregate, whose old major derives from its event base type.
/// </summary>
[Aggregate("catalog.gadget")]
public sealed class GadgetGrain : JournaledAggregate<WidgetState, GadgetEvent>
{
    /// <inheritdoc />
    protected override void Apply(WidgetState state, IJournalEnvelope<GadgetEvent> envelope)
    {
    }
}
