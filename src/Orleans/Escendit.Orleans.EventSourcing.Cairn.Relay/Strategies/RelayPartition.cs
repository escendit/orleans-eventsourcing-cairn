// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// A part of the journal that a strategy relays on its own, under a claim that one relay instance holds at a time.
/// </summary>
/// <param name="Name">The partition's name, stable across instances, such as an aggregate type.</param>
public sealed record RelayPartition(string Name);
