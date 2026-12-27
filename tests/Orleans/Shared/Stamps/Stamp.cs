// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// The metadata of one event, as a stamped order's state recorded it from the event's envelope.
/// </summary>
/// <param name="Id">The CloudEvent <c>id</c>.</param>
/// <param name="Organization">The organization.</param>
/// <param name="Source">The CloudEvent <c>source</c>.</param>
/// <param name="OccurredAt">The CloudEvent <c>time</c>.</param>
/// <param name="RaisedAt">The time the event was raised.</param>
/// <param name="AuthType">The kind of actor.</param>
/// <param name="AuthId">The actor.</param>
/// <param name="CorrelationId">The correlation id.</param>
/// <param name="CausationId">The causation id.</param>
/// <param name="TraceParent">The W3C trace parent.</param>
/// <param name="TraceState">The W3C trace state.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.stamp")]
public sealed record Stamp(
    [property: Id(0), JsonPropertyName("id")] Guid Id,
    [property: Id(1), JsonPropertyName("organization")] string Organization,
    [property: Id(2), JsonPropertyName("source")] string? Source,
    [property: Id(3), JsonPropertyName("occurredAt")] DateTimeOffset OccurredAt,
    [property: Id(4), JsonPropertyName("raisedAt")] DateTimeOffset RaisedAt,
    [property: Id(5), JsonPropertyName("authType")] string AuthType,
    [property: Id(6), JsonPropertyName("authId")] string AuthId,
    [property: Id(7), JsonPropertyName("correlationId")] Guid? CorrelationId,
    [property: Id(8), JsonPropertyName("causationId")] Guid? CausationId,
    [property: Id(9), JsonPropertyName("traceParent")] string? TraceParent,
    [property: Id(10), JsonPropertyName("traceState")] string? TraceState)
{
    /// <summary>
    /// Records the metadata of an envelope.
    /// </summary>
    /// <param name="envelope">The envelope.</param>
    /// <returns>Its metadata.</returns>
    public static Stamp Of(IJournalEnvelope<IJournalEvent> envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return new Stamp(
            envelope.Id,
            envelope.Organization,
            envelope.Source,
            envelope.OccurredAt,
            envelope.RaisedAt,
            envelope.AuthType,
            envelope.AuthId,
            envelope.CorrelationId,
            envelope.CausationId,
            envelope.TraceParent,
            envelope.TraceState);
    }
}
