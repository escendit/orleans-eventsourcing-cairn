// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

/// <summary>
/// What one writer of a <see cref="WriteConflictScenario"/> did and saw.
/// </summary>
/// <param name="Loaded">The writer's view after it loaded the stream, before any withdrawal.</param>
/// <param name="Result">The result of the writer's withdrawal.</param>
/// <param name="Report">The writer's view and recorded storage calls after both withdrawals.</param>
public sealed record WriterOutcome(ConflictProbeReport Loaded, WithdrawalResult Result, ConflictProbeReport Report);
