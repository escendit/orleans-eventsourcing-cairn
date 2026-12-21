// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A lamp was lit: major 2, which added the colour. Only read and upcast.
/// </summary>
/// <param name="Brightness">How bright, in percent.</param>
/// <param name="Colour">The light's colour.</param>
public sealed record LampLitV2(int Brightness, string Colour) : IJournalEvent;
