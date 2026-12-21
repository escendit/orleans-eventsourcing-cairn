// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// One event as the journal stores it: a CloudEvent, with the times Cairn records. Everything here is stored exactly
/// as given and never rewritten.
/// </summary>
/// <remarks>
/// The organization, aggregate id, and version come from the stream and the append, not from the event. The
/// <c>specversion</c> and <c>subject</c> attributes are derived, not stored. Text attributes are UTF-8 in any script,
/// but must not hold a NUL or a lone surrogate, which the journal can't store. <see cref="Source"/>,
/// <see cref="Type"/>, <see cref="DataSchema"/>, <see cref="DataRef"/>, <see cref="TraceParent"/>, and
/// <see cref="AuthType"/> hold no white space; <see cref="AuthId"/> and <see cref="PartitionKey"/>, when set, aren't
/// empty or only white space.
/// </remarks>
public sealed record JournalEvent
{
    /// <summary>
    /// Gets the CloudEvent <c>id</c>: a UUIDv7, generated once when the event is raised and reused on every retry.
    /// </summary>
    /// <value>The event id, unique across the journal table.</value>
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>source</c>.
    /// </summary>
    /// <value>The source.</value>
    public required string Source { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>type</c>, the event's stored identity, such as
    /// <c>com.example.sales.order.placed.v1</c>.
    /// </summary>
    /// <value>The type.</value>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>datacontenttype</c>.
    /// </summary>
    /// <value>The media type of <see cref="Data"/>, such as <c>application/json</c>.</value>
    public required string DataContentType { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>dataschema</c>.
    /// </summary>
    /// <value>The schema URI, or <see langword="null"/>.</value>
    public string? DataSchema { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>partitionkey</c> (Partitioning extension).
    /// </summary>
    /// <value>The partition key, or <see langword="null"/>.</value>
    public string? PartitionKey { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>data</c>: UTF-8 JSON, stored in a <c>json</c> column and read back as exactly these
    /// bytes. The journal never parses or normalizes it.
    /// </summary>
    /// <value>The data, or <see langword="null"/> when the event has none.</value>
    public ReadOnlyMemory<byte>? Data { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>dataref</c> (Claim Check extension).
    /// </summary>
    /// <value>The reference to the data, or <see langword="null"/>.</value>
    public string? DataRef { get; init; }

    /// <summary>
    /// Gets the correlation id, which groups the events of one business transaction.
    /// </summary>
    /// <value>The correlation id, or <see langword="null"/>.</value>
    public Guid? CorrelationId { get; init; }

    /// <summary>
    /// Gets the causation id: the id of the message or event that caused this one.
    /// </summary>
    /// <value>The causation id, or <see langword="null"/>.</value>
    public Guid? CausationId { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>traceparent</c> (Distributed Tracing extension).
    /// </summary>
    /// <value>The W3C trace parent, or <see langword="null"/>.</value>
    public string? TraceParent { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>tracestate</c> (Distributed Tracing extension).
    /// </summary>
    /// <value>The W3C trace state, or <see langword="null"/>.</value>
    public string? TraceState { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>authtype</c> (Auth Context extension): the kind of actor that triggered the event.
    /// </summary>
    /// <value>The actor type.</value>
    public required string AuthType { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>authid</c> (Auth Context extension): the actor that triggered the event.
    /// </summary>
    /// <value>The actor id.</value>
    public required string AuthId { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>time</c>, stored as <c>occurred_at</c>.
    /// </summary>
    /// <value>A UTC time (offset zero) in whole microseconds, so it round-trips unchanged.</value>
    public required DateTimeOffset OccurredAt { get; init; }

    /// <summary>
    /// Gets the time the grain raised the event, from its <see cref="TimeProvider"/>, stored as <c>raised_at</c>.
    /// </summary>
    /// <value>A UTC time (offset zero) in whole microseconds, so it round-trips unchanged.</value>
    public required DateTimeOffset RaisedAt { get; init; }
}
