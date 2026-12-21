// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// An event of the <c>catalog.widget</c> aggregate, which the checks tests register incompletely.
/// </summary>
public abstract record WidgetEvent : IJournalEvent;
