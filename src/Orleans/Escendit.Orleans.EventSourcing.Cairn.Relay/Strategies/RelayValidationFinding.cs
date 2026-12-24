// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// Something a strategy's startup checks found: a table, a column, a right, or a schema version the relay needs and
/// doesn't have, or more than it needs.
/// </summary>
/// <param name="AggregateType">The aggregate type it's about, or <see langword="null"/> for the whole journal.</param>
/// <param name="Severity">Whether the relay can work with it.</param>
/// <param name="Message">What was found, and what to do about it. It holds no data from the journal.</param>
public sealed record RelayValidationFinding(string? AggregateType, RelayFindingSeverity Severity, string Message);
