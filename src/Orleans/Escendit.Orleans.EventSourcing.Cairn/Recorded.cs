// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using System.Runtime.Serialization;
using global::Orleans;

/// <summary>
/// An event a journal aggregate raised, with the metadata created once when it was raised: the entries of the
/// aggregate's log.
/// </summary>
/// <remarks>
/// <para>
/// Only <c>Execute</c> creates one. Under the <c>LogStorage</c> provider, Orleans stores the whole log of them in grain
/// storage, by default as JSON, so the event types must be serializable by Orleans' grain storage serializer too.
/// </para>
/// <para>
/// <c>[DataContract]</c> lets JSON serializers that honour it, such as Orleans' default grain storage serializer, read
/// one back through its internal constructor and setters.
/// </para>
/// </remarks>
/// <typeparam name="TEvent">The aggregate's event base type.</typeparam>
[GenerateSerializer]
[Alias("cairn.recorded`1")]
[DataContract]
public sealed class Recorded<TEvent>
    where TEvent : class, IJournalEvent
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Recorded{TEvent}"/> class. Its values are set when it's created,
    /// and by serializers, which set every property.
    /// </summary>
    internal Recorded()
    {
    }

    /// <summary>
    /// Gets the event.
    /// </summary>
    /// <value>The event.</value>
    [Id(0)]
    [DataMember]
    public TEvent Event { get; internal init; } = default!;

    /// <summary>
    /// Gets the CloudEvent <c>id</c>, from the silo's <see cref="IJournalEventIdGenerator"/>.
    /// </summary>
    /// <value>The id.</value>
    [Id(1)]
    [DataMember]
    public Guid Id { get; internal init; }

    /// <summary>
    /// Gets the organization the event belongs to, from the grain key.
    /// </summary>
    /// <value>The organization, such as <c>org-01</c>.</value>
    [Id(2)]
    [DataMember]
    public string Organization { get; internal init; } = string.Empty;

    /// <summary>
    /// Gets the CloudEvent <c>time</c>, stored as <c>occurred_at</c>.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    [Id(3)]
    [DataMember]
    public DateTimeOffset OccurredAt { get; internal init; }

    /// <summary>
    /// Gets the time the event was raised, from the silo's <see cref="TimeProvider"/>, stored as <c>raised_at</c>.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    [Id(4)]
    [DataMember]
    public DateTimeOffset RaisedAt { get; internal init; }

    /// <summary>
    /// Gets the CloudEvent <c>authtype</c>: the kind of actor that triggered the event.
    /// </summary>
    /// <value>The actor type, from <see cref="JournalRequestContext.AuthType"/>.</value>
    [Id(5)]
    [DataMember]
    public string AuthType { get; internal init; } = string.Empty;

    /// <summary>
    /// Gets the CloudEvent <c>authid</c>: the actor that triggered the event.
    /// </summary>
    /// <value>The actor id, from <see cref="JournalRequestContext.AuthId"/>.</value>
    [Id(6)]
    [DataMember]
    public string AuthId { get; internal init; } = string.Empty;

    /// <summary>
    /// Gets the correlation id, which groups the events of one business transaction.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CorrelationId"/>, or <see langword="null"/>.</value>
    [Id(7)]
    [DataMember]
    public Guid? CorrelationId { get; internal init; }

    /// <summary>
    /// Gets the causation id: the id of the message or event that caused this one.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CausationId"/>, or <see langword="null"/>.</value>
    [Id(8)]
    [DataMember]
    public Guid? CausationId { get; internal init; }

    /// <summary>
    /// Gets the W3C trace parent of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceParent"/>, or <see langword="null"/>.</value>
    [Id(9)]
    [DataMember]
    public string? TraceParent { get; internal init; }

    /// <summary>
    /// Gets the W3C trace state of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceState"/>, or <see langword="null"/>.</value>
    [Id(10)]
    [DataMember]
    public string? TraceState { get; internal init; }
}
