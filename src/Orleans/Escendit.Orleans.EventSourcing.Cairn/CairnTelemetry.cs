// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// The names of Cairn's telemetry, for a host to collect: its spans come from an <c>ActivitySource</c>, and its metrics
/// from a <c>Meter</c>, both from <c>System.Diagnostics</c>.
/// </summary>
/// <remarks>
/// Cairn references no OpenTelemetry package. A host that uses OpenTelemetry adds the source and the meter by name:
/// <c>tracing.AddSource(CairnTelemetry.ActivitySourceName)</c> and <c>metrics.AddMeter(CairnTelemetry.MeterName)</c>.
/// Spans, metrics, and logs carry the aggregate type, never the organization, the aggregate id, or an event's data.
/// </remarks>
public static class CairnTelemetry
{
    /// <summary>
    /// The name of the <c>ActivitySource</c> of the journal's spans: <c>cairn.journal.append</c> and
    /// <c>cairn.journal.read</c>.
    /// </summary>
    public const string ActivitySourceName = "Escendit.Orleans.EventSourcing.Cairn";

    /// <summary>
    /// The name of the <c>Meter</c> of the journal's metrics, such as <c>cairn.journal.appends</c>.
    /// </summary>
    public const string MeterName = "Escendit.Orleans.EventSourcing.Cairn";
}
