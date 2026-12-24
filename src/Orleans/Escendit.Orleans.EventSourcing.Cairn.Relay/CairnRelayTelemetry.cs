// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

/// <summary>
/// The names of the relay's telemetry, for a host to collect: its spans come from an <c>ActivitySource</c>, and its
/// metrics from a <c>Meter</c>, both from <c>System.Diagnostics</c>, under the same names as the journal's (ADR 0007).
/// </summary>
/// <remarks>
/// The relay references no OpenTelemetry package. A host that uses OpenTelemetry adds the source and the meter by
/// name: <c>tracing.AddSource(CairnRelayTelemetry.ActivitySourceName)</c> and
/// <c>metrics.AddMeter(CairnRelayTelemetry.MeterName)</c>. A host that already collects the journal's gets the relay's
/// too. Spans and metrics carry the relay's name and the aggregate type, never the organization, the aggregate id, or
/// an event's data.
/// </remarks>
public static class CairnRelayTelemetry
{
    /// <summary>
    /// The name of the <c>ActivitySource</c> of the relay's spans, such as <c>cairn.relay.publish</c>.
    /// </summary>
    public const string ActivitySourceName = "Escendit.Orleans.EventSourcing.Cairn";

    /// <summary>
    /// The name of the <c>Meter</c> of the relay's metrics, such as <c>cairn.relay.publishes</c>.
    /// </summary>
    public const string MeterName = "Escendit.Orleans.EventSourcing.Cairn";
}
