// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A lamp was lit: the current major, 3, which added the room.
/// </summary>
/// <param name="Brightness">How bright, in percent.</param>
/// <param name="Colour">The light's colour, which major 2 added.</param>
/// <param name="Room">The room the lamp is in.</param>
public sealed record LampLit(int Brightness, string Colour, string Room) : LampEvent;
