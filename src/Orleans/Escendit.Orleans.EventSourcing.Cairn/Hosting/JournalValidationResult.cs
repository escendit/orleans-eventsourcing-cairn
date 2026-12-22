// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Hosting;

/// <summary>
/// One outcome of the journal validation.
/// </summary>
/// <param name="Status">Whether it has run, and passed.</param>
/// <param name="Messages">The warnings when it passed, the problems when it failed, and none while pending.</param>
internal sealed record JournalValidationResult(JournalValidationStatus Status, IReadOnlyList<string> Messages);
