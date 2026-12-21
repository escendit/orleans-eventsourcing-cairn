// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A gadget was created: the current major, 2.
/// </summary>
/// <param name="Name">The gadget's name.</param>
/// <param name="Colour">The gadget's colour, which major 2 added.</param>
public sealed record GadgetCreated(string Name, string Colour) : GadgetEvent;
