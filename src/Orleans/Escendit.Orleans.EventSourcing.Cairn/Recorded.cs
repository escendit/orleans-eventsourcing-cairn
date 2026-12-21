// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using global::Orleans;

/// <summary>
/// An event a journal aggregate raised, with the metadata created once when it was raised: the entries of the
/// aggregate's log.
/// </summary>
/// <remarks>
/// Only <c>Execute</c> creates one. Under the <c>LogStorage</c> provider, Orleans stores the whole log of them in grain
/// storage, so the event type must be serializable by Orleans too (<c>[GenerateSerializer]</c>).
/// </remarks>
/// <typeparam name="TEvent">The aggregate's event base type.</typeparam>
[GenerateSerializer]
[Alias("cairn.recorded`1")]
public sealed class Recorded<TEvent>
    where TEvent : class, IJournalEvent
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Recorded{TEvent}"/> class.
    /// </summary>
    /// <param name="event">The event.</param>
    /// <param name="id">The CloudEvent <c>id</c>.</param>
    /// <param name="organization">The organization, from the grain key.</param>
    /// <param name="occurredAt">The CloudEvent <c>time</c>.</param>
    /// <param name="raisedAt">The time the event was raised.</param>
    /// <param name="authType">The kind of actor that triggered the event.</param>
    /// <param name="authId">The actor that triggered the event.</param>
    /// <param name="correlationId">The correlation id, or <see langword="null"/>.</param>
    /// <param name="causationId">The causation id, or <see langword="null"/>.</param>
    /// <param name="traceParent">The W3C trace parent, or <see langword="null"/>.</param>
    /// <param name="traceState">The W3C trace state, or <see langword="null"/>.</param>
    internal Recorded(
        TEvent @event,
        Guid id,
        string organization,
        DateTimeOffset occurredAt,
        DateTimeOffset raisedAt,
        string authType,
        string authId,
        Guid? correlationId,
        Guid? causationId,
        string? traceParent,
        string? traceState)
    {
        Event = @event;
        Id = id;
        Organization = organization;
        OccurredAt = occurredAt;
        RaisedAt = raisedAt;
        AuthType = authType;
        AuthId = authId;
        CorrelationId = correlationId;
        CausationId = causationId;
        TraceParent = traceParent;
        TraceState = traceState;
    }

    /// <summary>
    /// Gets the event.
    /// </summary>
    /// <value>The event.</value>
    [Id(0)]
    public TEvent Event { get; }

    /// <summary>
    /// Gets the CloudEvent <c>id</c>, from the silo's <see cref="IJournalEventIdGenerator"/>.
    /// </summary>
    /// <value>The id.</value>
    [Id(1)]
    public Guid Id { get; }

    /// <summary>
    /// Gets the organization the event belongs to, from the grain key.
    /// </summary>
    /// <value>The organization, such as <c>org-01</c>.</value>
    [Id(2)]
    public string Organization { get; }

    /// <summary>
    /// Gets the CloudEvent <c>time</c>, stored as <c>occurred_at</c>.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    [Id(3)]
    public DateTimeOffset OccurredAt { get; }

    /// <summary>
    /// Gets the time the event was raised, from the silo's <see cref="TimeProvider"/>, stored as <c>raised_at</c>.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    [Id(4)]
    public DateTimeOffset RaisedAt { get; }

    /// <summary>
    /// Gets the CloudEvent <c>authtype</c>: the kind of actor that triggered the event.
    /// </summary>
    /// <value>The actor type, from <see cref="JournalRequestContext.AuthType"/>.</value>
    [Id(5)]
    public string AuthType { get; }

    /// <summary>
    /// Gets the CloudEvent <c>authid</c>: the actor that triggered the event.
    /// </summary>
    /// <value>The actor id, from <see cref="JournalRequestContext.AuthId"/>.</value>
    [Id(6)]
    public string AuthId { get; }

    /// <summary>
    /// Gets the correlation id, which groups the events of one business transaction.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CorrelationId"/>, or <see langword="null"/>.</value>
    [Id(7)]
    public Guid? CorrelationId { get; }

    /// <summary>
    /// Gets the causation id: the id of the message or event that caused this one.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CausationId"/>, or <see langword="null"/>.</value>
    [Id(8)]
    public Guid? CausationId { get; }

    /// <summary>
    /// Gets the W3C trace parent of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceParent"/>, or <see langword="null"/>.</value>
    [Id(9)]
    public string? TraceParent { get; }

    /// <summary>
    /// Gets the W3C trace state of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceState"/>, or <see langword="null"/>.</value>
    [Id(10)]
    public string? TraceState { get; }
}
