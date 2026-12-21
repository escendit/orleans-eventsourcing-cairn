// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// The state of the <c>catalog.widget</c> aggregate.
/// </summary>
public sealed class WidgetState
{
    /// <summary>
    /// Gets or sets the widget's name.
    /// </summary>
    /// <value>The name.</value>
    public string? Name { get; set; }
}
