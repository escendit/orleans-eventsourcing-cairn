// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// Money was taken out of the account.
/// </summary>
/// <param name="Amount">The amount taken out.</param>
/// <param name="EventId">A deterministic tag that identifies the event.</param>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.withdrawn")]
public sealed record Withdrawn([property: Id(0)] int Amount, string EventId) : ConflictProbeEvent(EventId);
