// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A widget was created.
/// </summary>
/// <param name="Name">The widget's name.</param>
public sealed record WidgetCreated(string Name) : WidgetEvent;
