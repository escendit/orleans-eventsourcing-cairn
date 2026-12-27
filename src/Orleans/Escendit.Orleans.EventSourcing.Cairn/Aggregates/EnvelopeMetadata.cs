// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

/// <summary>
/// The metadata of one event, without the event: what an envelope is created from, when the event is raised and when
/// it's read back.
/// </summary>
/// <param name="Id">The CloudEvent <c>id</c>.</param>
/// <param name="Organization">The organization, from the grain key.</param>
/// <param name="Source">The CloudEvent <c>source</c>.</param>
/// <param name="OccurredAt">The CloudEvent <c>time</c>.</param>
/// <param name="RaisedAt">The time the event was raised.</param>
/// <param name="AuthType">The kind of actor that triggered the event.</param>
/// <param name="AuthId">The actor that triggered the event.</param>
/// <param name="CorrelationId">The correlation id, or <see langword="null"/>.</param>
/// <param name="CausationId">The causation id, or <see langword="null"/>.</param>
/// <param name="TraceParent">The W3C trace parent, or <see langword="null"/>.</param>
/// <param name="TraceState">The W3C trace state, or <see langword="null"/>.</param>
internal readonly record struct EnvelopeMetadata(
    Guid Id,
    string Organization,
    string Source,
    DateTimeOffset OccurredAt,
    DateTimeOffset RaisedAt,
    string AuthType,
    string AuthId,
    Guid? CorrelationId,
    Guid? CausationId,
    string? TraceParent,
    string? TraceState);
