// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// An event of a journal aggregate with the metadata created when it was raised: the entries of the aggregate's log,
/// and what its state's <c>Apply</c> methods receive.
/// </summary>
/// <remarks>
/// <para>
/// The metadata is the same when the event is raised and when it's read back from the journal, so a state folds an
/// event the same way on both paths. It's only what's known when the event is raised: the aggregate's version and the
/// time the journal recorded the event aren't in it, because a state that used them would fold differently on the
/// two paths. Upcasters change the event, never its metadata.
/// </para>
/// <para>
/// It's covariant: an envelope Cairn creates has the event's exact registered type, such as
/// <c>JournalEnvelope&lt;OrderPlaced&gt;</c>, so it's also an <c>IJournalEnvelope&lt;OrderEvent&gt;</c>, and one for
/// every type in between. A state can take <c>IJournalEnvelope&lt;OrderPlaced&gt;</c>, or one for a base type of
/// several events.
/// </para>
/// </remarks>
/// <typeparam name="TEvent">The event's type, or a type it derives from.</typeparam>
public interface IJournalEnvelope<out TEvent>
    where TEvent : class, IJournalEvent
{
    /// <summary>
    /// Gets the event, in its current shape: the CloudEvent <c>data</c>.
    /// </summary>
    /// <value>The event.</value>
    TEvent Data { get; }

    /// <summary>
    /// Gets the CloudEvent <c>id</c>, from the silo's <see cref="IJournalEventIdGenerator"/>.
    /// </summary>
    /// <value>The id.</value>
    Guid Id { get; }

    /// <summary>
    /// Gets the organization the event belongs to, from the grain key.
    /// </summary>
    /// <value>The organization, such as <c>org-01</c>.</value>
    string Organization { get; }

    /// <summary>
    /// Gets the CloudEvent <c>source</c>: the call's <see cref="JournalRequestContext.Source"/>, or else the silo's
    /// <see cref="EventJournalOptions.Source"/>.
    /// </summary>
    /// <value>
    /// The source, such as <c>/sales/order-service</c>. Never <see langword="null"/> in an envelope Cairn created or
    /// read back; <see langword="null"/> in one built by hand without it, which the silo's source stands for.
    /// </value>
    string? Source { get; }

    /// <summary>
    /// Gets the CloudEvent <c>time</c>, stored as <c>occurred_at</c>: when the event occurred.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    DateTimeOffset OccurredAt { get; }

    /// <summary>
    /// Gets the time the event was raised, from the silo's <see cref="TimeProvider"/>, stored as <c>raised_at</c>.
    /// </summary>
    /// <value>A UTC time in whole microseconds.</value>
    DateTimeOffset RaisedAt { get; }

    /// <summary>
    /// Gets the CloudEvent <c>authtype</c>: the kind of actor that triggered the event.
    /// </summary>
    /// <value>The actor type, from <see cref="JournalRequestContext.AuthType"/>.</value>
    string AuthType { get; }

    /// <summary>
    /// Gets the CloudEvent <c>authid</c>: the actor that triggered the event.
    /// </summary>
    /// <value>The actor id, from <see cref="JournalRequestContext.AuthId"/>.</value>
    string AuthId { get; }

    /// <summary>
    /// Gets the correlation id, which groups the events of one business transaction.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CorrelationId"/>, or <see langword="null"/>.</value>
    Guid? CorrelationId { get; }

    /// <summary>
    /// Gets the causation id: the id of the message or event that caused this one.
    /// </summary>
    /// <value>The id from <see cref="JournalRequestContext.CausationId"/>, or <see langword="null"/>.</value>
    Guid? CausationId { get; }

    /// <summary>
    /// Gets the W3C trace parent of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceParent"/>, or <see langword="null"/>.</value>
    string? TraceParent { get; }

    /// <summary>
    /// Gets the W3C trace state of the call that raised the event.
    /// </summary>
    /// <value>The value from <see cref="JournalRequestContext.TraceState"/>, or <see langword="null"/>.</value>
    string? TraceState { get; }
}
