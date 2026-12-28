// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats;

using System.Globalization;
using CloudNative.CloudEvents;
using CloudNative.CloudEvents.Extensions;
using global::Orleans.Runtime;

/// <summary>
/// Maps a relayed event to the CloudEvent and the stream of the <c>Escendit.Orleans.Streaming.Nats</c> provider,
/// <b>as stored, and never upcast</b> (see ADR 0012).
/// </summary>
/// <remarks>
/// <para>
/// Every stored attribute is set as written: <c>id</c>, <c>source</c>, <c>type</c>, <c>time</c> (the event's
/// <c>occurred_at</c>), <c>datacontenttype</c>, <c>dataschema</c>, and <c>subject</c> (the aggregate id), and
/// <c>data</c> as the stored bytes. The extensions are <c>organization</c>, <c>aggregatetype</c>,
/// <c>aggregateversion</c>, <c>partitionkey</c>, <c>authtype</c>, <c>authid</c>, <c>raisedat</c>, and
/// <c>recordedat</c>, and <c>dataref</c>, <c>correlationid</c>, <c>causationid</c>, <c>traceparent</c>, and
/// <c>tracestate</c> when the row has them.
/// </para>
/// <para>
/// A row without a <c>partitionkey</c> gets the provider's default, <see cref="DefaultPartitionKey"/>, so all event
/// types of an aggregate share a JetStream partition. A stored one is kept, and puts the event in its own key's
/// partition.
/// </para>
/// </remarks>
public static class RelayedEventCloudEvents
{
    /// <summary>
    /// The separator of the parts of a partition key and a stream key.
    /// </summary>
    private const char KeySeparator = '/';

    private static readonly CloudEventAttribute Organization = Extension("organization", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute AggregateType = Extension("aggregatetype", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute AggregateVersion =
        Extension("aggregateversion", CloudEventAttributeType.Integer);

    private static readonly CloudEventAttribute DataRef = Extension("dataref", CloudEventAttributeType.UriReference);

    private static readonly CloudEventAttribute CorrelationId = Extension("correlationid", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute CausationId = Extension("causationid", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute TraceParent = Extension("traceparent", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute TraceState = Extension("tracestate", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute AuthType = Extension("authtype", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute AuthId = Extension("authid", CloudEventAttributeType.String);

    private static readonly CloudEventAttribute RaisedAt = Extension("raisedat", CloudEventAttributeType.Timestamp);

    private static readonly CloudEventAttribute RecordedAt = Extension("recordedat", CloudEventAttributeType.Timestamp);

    /// <summary>
    /// Maps a relayed event to the provider's CloudEvent, as stored.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">
    /// The provider's type prefix, such as <c>com.example.</c>: the part of every <c>type</c> that isn't in its stream.
    /// </param>
    /// <returns>The CloudEvent.</returns>
    /// <exception cref="RelayedEventNotPublishableException">The provider can never publish the event.</exception>
    public static CloudEvent ToCloudEvent(RelayedEvent relayedEvent, string typePrefix)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        ArgumentNullException.ThrowIfNull(typePrefix);
        RelayedEventNatsCheck.ThrowIfNotPublishable(relayedEvent, typePrefix);
        return MapCloudEvent(relayedEvent, typePrefix);
    }

    /// <summary>
    /// Returns the provider's default partition key of an event, <c>{organization}/{domain}/{entity}/{aggregate-id}</c>,
    /// with the domain and the entity from its <c>type</c>: the key every event type of an aggregate shares.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix, such as <c>com.example.</c>.</param>
    /// <returns>The partition key, such as <c>org-01/sales/order/order-12345</c>.</returns>
    /// <exception cref="RelayedEventNotPublishableException">The provider can never publish the event.</exception>
    public static string DefaultPartitionKey(RelayedEvent relayedEvent, string typePrefix)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        ArgumentNullException.ThrowIfNull(typePrefix);
        RelayedEventNatsCheck.ThrowIfNotPublishable(relayedEvent, typePrefix);
        return FormatDefaultPartitionKey(relayedEvent, typePrefix);
    }

    /// <summary>
    /// Returns the provider's stream of an event: the namespace is its <c>type</c> without the prefix, and the key
    /// <c>{organization}/{aggregate-id}</c>, as the provider's <c>DefaultCloudEventStreamIdMapper</c> maps its CloudEvent.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix, such as <c>com.example.</c>.</param>
    /// <returns>The stream id, such as <c>sales.order.placed.v1/org-01/order-12345</c>.</returns>
    /// <exception cref="RelayedEventNotPublishableException">The provider can never publish the event.</exception>
    public static StreamId GetStreamId(RelayedEvent relayedEvent, string typePrefix)
    {
        ArgumentNullException.ThrowIfNull(relayedEvent);
        ArgumentNullException.ThrowIfNull(typePrefix);
        RelayedEventNatsCheck.ThrowIfNotPublishable(relayedEvent, typePrefix);
        return MapStreamId(relayedEvent, typePrefix);
    }

    /// <summary>
    /// Maps an event that's been checked (<see cref="RelayedEventNatsCheck"/>) to its CloudEvent.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix.</param>
    /// <returns>The CloudEvent.</returns>
    internal static CloudEvent MapCloudEvent(RelayedEvent relayedEvent, string typePrefix)
    {
        var cloudEvent = new CloudEvent(CloudEventsSpecVersion.V1_0)
        {
            Id = relayedEvent.Id.ToString("D", CultureInfo.InvariantCulture),
            Source = new Uri(relayedEvent.Source, UriKind.RelativeOrAbsolute),
            Type = relayedEvent.Type,
            Time = relayedEvent.Time,
            DataContentType = relayedEvent.DataContentType,
            DataSchema = relayedEvent.DataSchema is { } dataSchema ? new Uri(dataSchema, UriKind.Absolute) : null,
            Subject = relayedEvent.Subject,
            Data = relayedEvent.Data?.ToArray(),
        };
        cloudEvent[Organization] = relayedEvent.Organization;
        cloudEvent[AggregateType] = relayedEvent.AggregateType;
        cloudEvent[AggregateVersion] = relayedEvent.AggregateVersion;
        cloudEvent[Partitioning.PartitionKeyAttribute] =
            relayedEvent.PartitionKey ?? FormatDefaultPartitionKey(relayedEvent, typePrefix);
        cloudEvent[AuthType] = relayedEvent.AuthType;
        cloudEvent[AuthId] = relayedEvent.AuthId;
        cloudEvent[RaisedAt] = relayedEvent.RaisedAt;
        cloudEvent[RecordedAt] = relayedEvent.RecordedAt;
        SetIfPresent(cloudEvent, DataRef, relayedEvent.DataRef is { } dataRef ? new Uri(dataRef, UriKind.RelativeOrAbsolute) : null);
        SetIfPresent(cloudEvent, CorrelationId, relayedEvent.CorrelationId?.ToString("D", CultureInfo.InvariantCulture));
        SetIfPresent(cloudEvent, CausationId, relayedEvent.CausationId?.ToString("D", CultureInfo.InvariantCulture));
        SetIfPresent(cloudEvent, TraceParent, relayedEvent.TraceParent);
        SetIfPresent(cloudEvent, TraceState, relayedEvent.TraceState);
        return cloudEvent;
    }

    /// <summary>
    /// Maps an event that's been checked (<see cref="RelayedEventNatsCheck"/>) to its stream.
    /// </summary>
    /// <param name="relayedEvent">The event.</param>
    /// <param name="typePrefix">The provider's type prefix.</param>
    /// <returns>The stream id.</returns>
    internal static StreamId MapStreamId(RelayedEvent relayedEvent, string typePrefix) =>
        StreamId.Create(
            relayedEvent.Type[typePrefix.Length..],
            $"{relayedEvent.Organization}{KeySeparator}{relayedEvent.Subject}");

    // The event is checked: its type is the prefix and four tokens.
    private static string FormatDefaultPartitionKey(RelayedEvent relayedEvent, string typePrefix)
    {
        var eventType = relayedEvent.Type.AsSpan(typePrefix.Length);
        var domainEnd = eventType.IndexOf('.');
        var entityEnd = domainEnd + 1 + eventType[(domainEnd + 1)..].IndexOf('.');
        return string.Join(
            KeySeparator,
            relayedEvent.Organization,
            eventType[..domainEnd].ToString(),
            eventType[(domainEnd + 1)..entityEnd].ToString(),
            relayedEvent.Subject);
    }

    private static CloudEventAttribute Extension(string name, CloudEventAttributeType type) =>
        CloudEventAttribute.CreateExtension(name, type);

    private static void SetIfPresent(CloudEvent cloudEvent, CloudEventAttribute attribute, object? value)
    {
        if (value is not null)
        {
            cloudEvent[attribute] = value;
        }
    }
}
