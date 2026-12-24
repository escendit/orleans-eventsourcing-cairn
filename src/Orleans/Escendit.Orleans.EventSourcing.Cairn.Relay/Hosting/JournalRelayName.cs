// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Hosting;

/// <summary>
/// Marks a relay's name as added, so a second relay can't take it.
/// </summary>
/// <param name="Name">The relay's name.</param>
internal sealed record JournalRelayName(string Name);
