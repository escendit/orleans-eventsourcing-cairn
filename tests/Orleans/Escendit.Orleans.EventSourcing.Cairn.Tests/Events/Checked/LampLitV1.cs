// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

/// <summary>
/// A lamp was lit: major 1. Only read and upcast.
/// </summary>
/// <param name="Brightness">How bright, in percent.</param>
public sealed record LampLitV1(int Brightness) : IJournalEvent;
