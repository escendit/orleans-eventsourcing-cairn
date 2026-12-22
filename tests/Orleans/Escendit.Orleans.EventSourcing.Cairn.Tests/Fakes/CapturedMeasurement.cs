// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

/// <summary>
/// One measurement a metric instrument recorded.
/// </summary>
/// <param name="Meter">The name of the instrument's meter.</param>
/// <param name="Instrument">The instrument's name.</param>
/// <param name="Value">The value.</param>
/// <param name="Tags">The tags.</param>
internal sealed record CapturedMeasurement(
    string Meter,
    string Instrument,
    double Value,
    IReadOnlyDictionary<string, object?> Tags);
