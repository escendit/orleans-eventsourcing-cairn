// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

using System.ComponentModel;
using Escendit.Orleans.EventSourcing.Cairn.Aggregates;

/// <summary>
/// Creates and narrows <see cref="JournalEnvelope{TEvent}"/>s.
/// </summary>
public static class JournalEnvelope
{
    /// <summary>
    /// Narrows an envelope to the type of its event, for an <c>Apply</c> that takes the narrower envelope.
    /// </summary>
    /// <remarks>
    /// The <c>Apply</c> override the Cairn source generator writes calls it, after it matched the event's type. An
    /// envelope Cairn created has the event's exact type already, so it's returned as it is, and nothing is
    /// allocated. One built by hand with a wider type, such as a <c>JournalEnvelope&lt;OrderEvent&gt;</c> that holds an
    /// <c>OrderPlaced</c>, is copied with the narrower type.
    /// </remarks>
    /// <typeparam name="TTo">
    /// The narrower event type, which the event is: a type it derives from, or an interface it implements.
    /// </typeparam>
    /// <typeparam name="TFrom">The envelope's event type.</typeparam>
    /// <param name="envelope">The envelope.</param>
    /// <returns>The same envelope, or a copy of it with the narrower type.</returns>
    /// <exception cref="ArgumentException">The envelope's event isn't a <typeparamref name="TTo"/>.</exception>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static IJournalEnvelope<TTo> Narrow<TTo, TFrom>(IJournalEnvelope<TFrom> envelope)
        where TTo : class, IJournalEvent
        where TFrom : class, IJournalEvent
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope is IJournalEnvelope<TTo> narrow)
        {
            return narrow;
        }

        if (envelope.Data is not TTo @event)
        {
            throw new ArgumentException(
                $"The envelope's event is a {envelope.Data?.GetType()}, not a {typeof(TTo)}.",
                nameof(envelope));
        }

        return new JournalEnvelope<TTo>
        {
            Data = @event,
            Id = envelope.Id,
            Organization = envelope.Organization,
            Source = envelope.Source,
            OccurredAt = envelope.OccurredAt,
            RaisedAt = envelope.RaisedAt,
            AuthType = envelope.AuthType,
            AuthId = envelope.AuthId,
            CorrelationId = envelope.CorrelationId,
            CausationId = envelope.CausationId,
            TraceParent = envelope.TraceParent,
            TraceState = envelope.TraceState,
        };
    }

    /// <summary>
    /// Creates an envelope of an event's exact type, from its metadata.
    /// </summary>
    /// <typeparam name="TEvent">The event's exact type.</typeparam>
    /// <param name="event">The event.</param>
    /// <param name="metadata">Its metadata.</param>
    /// <returns>The envelope.</returns>
    internal static JournalEnvelope<TEvent> Create<TEvent>(TEvent @event, EnvelopeMetadata metadata)
        where TEvent : class, IJournalEvent =>
        new()
        {
            Data = @event,
            Id = metadata.Id,
            Organization = metadata.Organization,
            Source = metadata.Source,
            OccurredAt = metadata.OccurredAt,
            RaisedAt = metadata.RaisedAt,
            AuthType = metadata.AuthType,
            AuthId = metadata.AuthId,
            CorrelationId = metadata.CorrelationId,
            CausationId = metadata.CausationId,
            TraceParent = metadata.TraceParent,
            TraceState = metadata.TraceState,
        };
}
