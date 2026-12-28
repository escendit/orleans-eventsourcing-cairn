// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;

using System.Globalization;

/// <summary>
/// The exception thrown when a relayed event can never be published to the NATS stream provider: an attribute breaks
/// the provider's rules, such as an aggregate id with a <c>.</c>, a <c>type</c> that isn't
/// <c>{prefix}{domain}.{entity}.{event}.v{major}</c>, or a missing <c>dataschema</c>.
/// </summary>
/// <remarks>
/// The relay retries the batch and never skips the event, so its partition stops until the event can be published,
/// as for any batch that can never be published (ADR 0007). The message names the event's id, the attribute, and the
/// reason, and never the organization or the aggregate id.
/// </remarks>
public sealed class RelayedEventNotPublishableException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RelayedEventNotPublishableException"/> class.
    /// </summary>
    public RelayedEventNotPublishableException()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RelayedEventNotPublishableException"/> class with a message.
    /// </summary>
    /// <param name="message">The message.</param>
    public RelayedEventNotPublishableException(string? message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RelayedEventNotPublishableException"/> class with a message and
    /// the exception that caused it.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public RelayedEventNotPublishableException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RelayedEventNotPublishableException"/> class for an event's
    /// attribute.
    /// </summary>
    /// <param name="eventId">The event's id.</param>
    /// <param name="attributeName">The CloudEvent attribute that breaks the provider's rules, such as <c>subject</c>.</param>
    /// <param name="reason">Why, without the attribute's value, such as <c>contains a '.'</c>.</param>
    public RelayedEventNotPublishableException(Guid eventId, string attributeName, string reason)
        : base(string.Format(
            CultureInfo.InvariantCulture,
            "The event {0} can never be published to NATS: its '{1}' {2}.",
            eventId,
            attributeName,
            reason))
    {
        EventId = eventId;
        AttributeName = attributeName;
        Reason = reason;
    }

    /// <summary>
    /// Gets the event's id, the CloudEvent <c>id</c>.
    /// </summary>
    /// <value>The id, or <see cref="Guid.Empty"/> when the exception wasn't created for an event.</value>
    public Guid EventId { get; }

    /// <summary>
    /// Gets the name of the CloudEvent attribute that breaks the provider's rules.
    /// </summary>
    /// <value>The name, such as <c>subject</c>, or <see langword="null"/>.</value>
    public string? AttributeName { get; }

    /// <summary>
    /// Gets why the attribute breaks the provider's rules, without its value.
    /// </summary>
    /// <value>The reason, such as <c>contains a '.'</c>, or <see langword="null"/>.</value>
    public string? Reason { get; }
}
