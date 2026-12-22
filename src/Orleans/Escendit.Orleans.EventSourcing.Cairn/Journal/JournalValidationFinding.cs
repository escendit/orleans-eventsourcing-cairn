// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// One thing an <see cref="IJournalValidator"/> found wrong with the journal.
/// </summary>
/// <param name="AggregateType">
/// The aggregate type it concerns, such as <c>sales.order</c>, or <see langword="null"/> when it concerns the whole
/// journal, such as its schema version.
/// </param>
/// <param name="Kind">What kind of problem it is.</param>
/// <param name="Message">What is wrong, and how to fix it.</param>
public sealed record JournalValidationFinding(string? AggregateType, JournalFindingKind Kind, string Message);
