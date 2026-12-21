// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// An event of the conflict probe account.
/// </summary>
/// <param name="EventId">A deterministic tag that identifies the event, such as <c>b-1</c>.</param>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.event")]
public abstract record ConflictProbeEvent([property: Id(0)] string EventId);
