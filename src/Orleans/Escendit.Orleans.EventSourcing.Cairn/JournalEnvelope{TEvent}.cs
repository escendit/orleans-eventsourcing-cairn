// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using System.Runtime.Serialization;
using global::Orleans;

/// <summary>
/// An event of a journal aggregate with its metadata: the <see cref="IJournalEnvelope{TEvent}"/> Cairn creates when the
/// event is raised, and again when it's read back from the journal.
/// </summary>
/// <remarks>
/// <para>
/// Cairn creates each one with the event's exact registered type, such as <c>JournalEnvelope&lt;OrderPlaced&gt;</c>.
/// Build one by hand only to test a state's <c>Apply</c> methods: an aggregate raises its events with <c>Execute</c>,
/// which creates their metadata.
/// </para>
/// <para>
/// Under the <c>LogStorage</c> provider, Orleans stores the whole log of them in grain storage, by default as JSON, so
/// the event types must be serializable by Orleans' grain storage serializer too. <c>[DataContract]</c> lets JSON
/// serializers that honour it, such as Orleans' default grain storage serializer, read one back.
/// </para>
/// </remarks>
/// <typeparam name="TEvent">The event's type.</typeparam>
[GenerateSerializer]
[Alias("cairn.envelope`1")]
[DataContract]
public sealed class JournalEnvelope<TEvent> : IJournalEnvelope<TEvent>
    where TEvent : class, IJournalEvent
{
    /// <inheritdoc />
    [Id(0)]
    [DataMember]
    public required TEvent Data { get; init; }

    /// <inheritdoc />
    [Id(1)]
    [DataMember]
    public required Guid Id { get; init; }

    /// <inheritdoc />
    [Id(2)]
    [DataMember]
    public required string Organization { get; init; }

    /// <inheritdoc />
    [Id(3)]
    [DataMember]
    public required DateTimeOffset OccurredAt { get; init; }

    /// <inheritdoc />
    [Id(4)]
    [DataMember]
    public required DateTimeOffset RaisedAt { get; init; }

    /// <inheritdoc />
    [Id(5)]
    [DataMember]
    public required string AuthType { get; init; }

    /// <inheritdoc />
    [Id(6)]
    [DataMember]
    public required string AuthId { get; init; }

    /// <inheritdoc />
    [Id(7)]
    [DataMember]
    public Guid? CorrelationId { get; init; }

    /// <inheritdoc />
    [Id(8)]
    [DataMember]
    public Guid? CausationId { get; init; }

    /// <inheritdoc />
    [Id(9)]
    [DataMember]
    public string? TraceParent { get; init; }

    /// <inheritdoc />
    [Id(10)]
    [DataMember]
    public string? TraceState { get; init; }

    /// <inheritdoc />
    [Id(11)]
    [DataMember]
    public string? Source { get; init; }
}
