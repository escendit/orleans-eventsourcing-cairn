// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.IntegrationTests.Aggregates;

/// <summary>
/// A journal row as PostgreSQL renders it, to compare rows byte for byte.
/// </summary>
/// <param name="Version">The row's version.</param>
/// <param name="Row">The whole row as text, every column included: <c>position</c> and <c>recorded_at</c> too.</param>
/// <param name="Data">The <c>data</c> column as text, which a <c>json</c> column keeps exactly as stored.</param>
public sealed record RawJournalRow(int Version, string Row, string? Data);
