// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay;

using global::Orleans;

/// <summary>
/// A stored event, as the relay publishes it: a CloudEvent built from the journal's row, <b>as stored, and never
/// upcast</b> (see ADR 0007).
/// </summary>
/// <remarks>
/// <para>
/// Every stored attribute is here as written, with <see cref="Data"/> as the stored bytes, and <see cref="Type"/>,
/// <see cref="DataSchema"/>, and <see cref="DataContentType"/> as the grain wrote them, so a consumer reads the major
/// version from <see cref="Type"/> and runs its own upcasters. <see cref="SpecVersion"/> is <c>1.0</c>, and
/// <see cref="Subject"/> the aggregate id. <see cref="Organization"/>, <see cref="AggregateType"/>, and
/// <see cref="AggregateVersion"/> are the extensions <c>organization</c>, <c>aggregatetype</c>, and
/// <c>aggregateversion</c>.
/// </para>
/// <para>
/// Delivery is at least once: a consumer deduplicates on <see cref="Id"/>, and orders a stream's events by
/// <see cref="AggregateVersion"/>. Orleans can serialize it, so it can be a stream item as it is.
/// </para>
/// </remarks>
[GenerateSerializer]
[Immutable]
[Alias("cairn.relayed-event")]
public sealed record RelayedEvent
{
    /// <summary>
    /// The CloudEvents version every relayed event follows.
    /// </summary>
    public const string CloudEventsSpecVersion = "1.0";

    /// <summary>
    /// Gets the CloudEvent <c>id</c>, a UUIDv7: what a consumer deduplicates on.
    /// </summary>
    /// <value>The id.</value>
    [Id(0)]
    public required Guid Id { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>source</c>.
    /// </summary>
    /// <value>The source, such as <c>/sales/order</c>.</value>
    [Id(1)]
    public required string Source { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>type</c>, which ends in the event's major version.
    /// </summary>
    /// <value>The type, such as <c>com.example.sales.order.placed.v1</c>.</value>
    [Id(2)]
    public required string Type { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>specversion</c>.
    /// </summary>
    /// <value><c>1.0</c>, <see cref="CloudEventsSpecVersion"/>.</value>
    [Id(21)]
    public string SpecVersion { get; init; } = CloudEventsSpecVersion;

    /// <summary>
    /// Gets the CloudEvent <c>subject</c>: the aggregate id.
    /// </summary>
    /// <value>The aggregate id, such as <c>order-01</c>.</value>
    [Id(3)]
    public required string Subject { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>time</c>: when the event occurred.
    /// </summary>
    /// <value>The time, as stored in <c>occurred_at</c>.</value>
    [Id(4)]
    public required DateTimeOffset Time { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>datacontenttype</c>.
    /// </summary>
    /// <value>The content type, such as <c>application/json</c>.</value>
    [Id(5)]
    public required string DataContentType { get; init; }

    /// <summary>
    /// Gets the CloudEvent <c>dataschema</c>, which carries the event's minor version.
    /// </summary>
    /// <value>The schema, or <see langword="null"/>.</value>
    [Id(6)]
    public string? DataSchema { get; init; }

    /// <summary>
    /// Gets the stored data, byte for byte, never upcast.
    /// </summary>
    /// <value>The data, or <see langword="null"/> when the event has none, or carries a <see cref="DataRef"/>.</value>
    [Id(7)]
    public ReadOnlyMemory<byte>? Data { get; init; }

    /// <summary>
    /// Gets the CloudEvents extension <c>dataref</c>: where the data is, when it isn't stored in the journal.
    /// </summary>
    /// <value>The reference, or <see langword="null"/>.</value>
    [Id(8)]
    public string? DataRef { get; init; }

    /// <summary>
    /// Gets the CloudEvents extension <c>partitionkey</c>.
    /// </summary>
    /// <value>The partition key, or <see langword="null"/>.</value>
    [Id(9)]
    public string? PartitionKey { get; init; }

    /// <summary>
    /// Gets the extension <c>correlationid</c>.
    /// </summary>
    /// <value>The correlation id, or <see langword="null"/>.</value>
    [Id(10)]
    public Guid? CorrelationId { get; init; }

    /// <summary>
    /// Gets the extension <c>causationid</c>.
    /// </summary>
    /// <value>The causation id, or <see langword="null"/>.</value>
    [Id(11)]
    public Guid? CausationId { get; init; }

    /// <summary>
    /// Gets the distributed tracing extension <c>traceparent</c>.
    /// </summary>
    /// <value>The trace parent, or <see langword="null"/>.</value>
    [Id(12)]
    public string? TraceParent { get; init; }

    /// <summary>
    /// Gets the distributed tracing extension <c>tracestate</c>.
    /// </summary>
    /// <value>The trace state, or <see langword="null"/>.</value>
    [Id(13)]
    public string? TraceState { get; init; }

    /// <summary>
    /// Gets the authentication context extension <c>authtype</c>.
    /// </summary>
    /// <value>The kind of principal, such as <c>user</c> or <c>service</c>.</value>
    [Id(14)]
    public required string AuthType { get; init; }

    /// <summary>
    /// Gets the authentication context extension <c>authid</c>.
    /// </summary>
    /// <value>The principal's id.</value>
    [Id(15)]
    public required string AuthId { get; init; }

    /// <summary>
    /// Gets when the grain raised the event.
    /// </summary>
    /// <value>The time, as stored in <c>raised_at</c>.</value>
    [Id(16)]
    public required DateTimeOffset RaisedAt { get; init; }

    /// <summary>
    /// Gets when the journal stored the event.
    /// </summary>
    /// <value>The time, as stored in <c>recorded_at</c>.</value>
    [Id(17)]
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>
    /// Gets the extension <c>organization</c>: the organization the event belongs to.
    /// </summary>
    /// <value>The organization, such as <c>org-01</c>.</value>
    [Id(18)]
    public required string Organization { get; init; }

    /// <summary>
    /// Gets the extension <c>aggregatetype</c>.
    /// </summary>
    /// <value>The aggregate type, such as <c>sales.order</c>.</value>
    [Id(19)]
    public required string AggregateType { get; init; }

    /// <summary>
    /// Gets the extension <c>aggregateversion</c>: the event's version in its stream, from 1. A consumer orders a
    /// stream's events by it.
    /// </summary>
    /// <value>The version.</value>
    [Id(20)]
    public required int AggregateVersion { get; init; }
}
