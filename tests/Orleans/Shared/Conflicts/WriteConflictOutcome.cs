// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

/// <summary>
/// The outcome of a <see cref="WriteConflictScenario"/>.
/// </summary>
/// <param name="WriterA">The writer that appends first.</param>
/// <param name="WriterB">The writer that appends second, at a version that's no longer current.</param>
/// <param name="Stored">The events in the stream at the end, in version order.</param>
public sealed record WriteConflictOutcome(
    WriterOutcome WriterA,
    WriterOutcome WriterB,
    IReadOnlyList<ConflictProbeEvent> Stored);
