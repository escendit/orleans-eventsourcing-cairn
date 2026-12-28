// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using System.Globalization;
using CloudNative.CloudEvents;
using CloudNative.CloudEvents.Extensions;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fixtures;
using Escendit.Orleans.Streaming.Nats.Mapping;
using global::Orleans.Runtime;
using Xunit;

/// <summary>
/// Tests the mapping of a relayed event to the NATS stream provider's CloudEvent and stream: as stored, and never
/// upcast (ADR 0012).
/// </summary>
public class RelayedEventCloudEventsTests
{
    private const string TypePrefix = RelayedEventFixture.TypePrefix;

    /// <summary>
    /// Every committed fixture maps to a CloudEvent with every stored attribute as stored, and its data byte for byte.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    [Theory]
    [MemberData(nameof(RelayedEventFixture.All), MemberType = typeof(RelayedEventFixture))]
    public void GivenFixtureWhenMappingThenEveryStoredAttributeIsAsStored(string fixture)
    {
        var (relayedEvent, row) = RelayedEventFixture.Load(fixture);

        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix);

        Assert.Equal(CloudEventsSpecVersion.V1_0, cloudEvent.SpecVersion);
        Assert.Equal(Text(row, "id"), cloudEvent.Id);
        Assert.Equal(Text(row, "source"), cloudEvent.Source?.OriginalString);
        Assert.Equal(Text(row, "type"), cloudEvent.Type);
        Assert.Equal(Time(row, "occurred_at"), cloudEvent.Time);
        Assert.Equal(Text(row, "datacontenttype"), cloudEvent.DataContentType);
        Assert.Equal(Text(row, "dataschema"), cloudEvent.DataSchema?.OriginalString);
        Assert.Equal(Text(row, "aggregate_id"), cloudEvent.Subject);
        Assert.Equal(relayedEvent.Data!.Value.ToArray(), Assert.IsType<byte[]>(cloudEvent.Data));
        Assert.Equal(Text(row, "organization"), cloudEvent["organization"]);
        Assert.Equal(Path.GetDirectoryName(fixture), cloudEvent["aggregatetype"]);
        Assert.Equal(row.GetProperty("version").GetInt32(), cloudEvent["aggregateversion"]);
        Assert.Equal(OptionalText(row, "dataref"), (cloudEvent["dataref"] as Uri)?.OriginalString);
        Assert.Equal(OptionalText(row, "correlationid"), cloudEvent["correlationid"]);
        Assert.Equal(OptionalText(row, "causationid"), cloudEvent["causationid"]);
        Assert.Equal(OptionalText(row, "traceparent"), cloudEvent["traceparent"]);
        Assert.Equal(OptionalText(row, "tracestate"), cloudEvent["tracestate"]);
        Assert.Equal(Text(row, "authtype"), cloudEvent["authtype"]);
        Assert.Equal(Text(row, "authid"), cloudEvent["authid"]);
        Assert.Equal(Time(row, "raised_at"), cloudEvent["raisedat"]);
        Assert.Equal(Time(row, "recorded_at"), cloudEvent["recordedat"]);
        Assert.Equal(
            OptionalText(row, "partitionkey") ?? RelayedEventCloudEvents.DefaultPartitionKey(relayedEvent, TypePrefix),
            cloudEvent[Partitioning.PartitionKeyAttribute]);
    }

    /// <summary>
    /// The extensions have the CloudEvents types the provider reads them as: <c>partitionkey</c> the SDK's,
    /// <c>dataref</c> a URI reference, <c>aggregateversion</c> an integer, <c>raisedat</c> and <c>recordedat</c>
    /// timestamps, and the others strings.
    /// </summary>
    [Fact]
    public void GivenEventWithEveryAttributeWhenMappingThenEachExtensionHasItsType()
    {
        var relayedEvent = RelayedEventFixture.Valid() with
        {
            DataRef = "https://example.com/data/1",
            PartitionKey = "org-01",
            CorrelationId = Guid.Parse("0194a3b2-6c00-7000-8000-0000000000c1"),
            CausationId = Guid.Parse("0194a3b2-6c00-7000-8000-0000000000c2"),
            TraceParent = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
            TraceState = "vendor=t61rcWkgMzE",
        };

        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix);

        var types = cloudEvent.GetPopulatedAttributes()
            .Where(attribute => attribute.Key.IsExtension)
            .ToDictionary(attribute => attribute.Key.Name, attribute => attribute.Key.Type, StringComparer.Ordinal);
        Assert.Equal(
            new Dictionary<string, CloudEventAttributeType>(StringComparer.Ordinal)
            {
                ["organization"] = CloudEventAttributeType.String,
                ["aggregatetype"] = CloudEventAttributeType.String,
                ["aggregateversion"] = CloudEventAttributeType.Integer,
                ["partitionkey"] = Partitioning.PartitionKeyAttribute.Type,
                ["dataref"] = CloudEventAttributeType.UriReference,
                ["correlationid"] = CloudEventAttributeType.String,
                ["causationid"] = CloudEventAttributeType.String,
                ["traceparent"] = CloudEventAttributeType.String,
                ["tracestate"] = CloudEventAttributeType.String,
                ["authtype"] = CloudEventAttributeType.String,
                ["authid"] = CloudEventAttributeType.String,
                ["raisedat"] = CloudEventAttributeType.Timestamp,
                ["recordedat"] = CloudEventAttributeType.Timestamp,
            },
            types);
        Assert.Equal("0194a3b2-6c00-7000-8000-0000000000c1", cloudEvent["correlationid"]);
    }

    /// <summary>
    /// An attribute the row doesn't have isn't set. (The SDK keeps <c>specversion</c> apart from the attributes.)
    /// </summary>
    [Fact]
    public void GivenEventWithoutOptionalAttributesWhenMappingThenTheyAreNotSet()
    {
        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(RelayedEventFixture.Valid(), TypePrefix);

        var names = cloudEvent.GetPopulatedAttributes().Select(attribute => attribute.Key.Name).Order(StringComparer.Ordinal);
        Assert.Equal(
            [
                "aggregatetype", "aggregateversion", "authid", "authtype", "datacontenttype", "dataschema", "id",
                "organization", "partitionkey", "raisedat", "recordedat", "source", "subject", "time", "type",
            ],
            names);
    }

    /// <summary>
    /// An event with no data, such as one that carries a <c>dataref</c>, maps to a CloudEvent with no data.
    /// </summary>
    [Fact]
    public void GivenEventWithoutDataWhenMappingThenTheCloudEventHasNoData()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Data = null, DataRef = "https://example.com/data/1" };

        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix);

        Assert.Null(cloudEvent.Data);
        Assert.Equal("https://example.com/data/1", (cloudEvent["dataref"] as Uri)?.OriginalString);
    }

    /// <summary>
    /// The default partition key is the provider's: <c>{organization}/{domain}/{entity}/{aggregate-id}</c>, with the
    /// domain and the entity from the type. The provider's README test vector is
    /// <c>org-01/sales/order/order-12345</c>.
    /// </summary>
    [Fact]
    public void GivenEventWithoutPartitionKeyWhenMappingThenItHasTheProvidersDefault()
    {
        var relayedEvent = RelayedEventFixture.Valid();

        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix);

        Assert.Equal("org-01/sales/order/order-12345", RelayedEventCloudEvents.DefaultPartitionKey(relayedEvent, TypePrefix));
        Assert.Equal("org-01/sales/order/order-12345", cloudEvent[Partitioning.PartitionKeyAttribute]);
    }

    /// <summary>
    /// An aggregate id that holds a <c>/</c> is the rest of the default partition key, as the provider's stream key
    /// keeps it.
    /// </summary>
    [Fact]
    public void GivenAggregateIdWithSlashWhenMappingThenTheDefaultPartitionKeyKeepsIt()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Subject = "order/12345" };

        Assert.Equal("org-01/sales/order/order/12345", RelayedEventCloudEvents.DefaultPartitionKey(relayedEvent, TypePrefix));
    }

    /// <summary>
    /// A stored partition key is published as stored, never replaced with the default.
    /// </summary>
    [Fact]
    public void GivenEventWithPartitionKeyWhenMappingThenItIsAsStored()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { PartitionKey = "org-01" };

        var cloudEvent = RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix);

        Assert.Equal("org-01", cloudEvent[Partitioning.PartitionKeyAttribute]);
    }

    /// <summary>
    /// Every committed fixture is published on the stream the provider's own mapper gives its CloudEvent: the type
    /// without the prefix, and <c>{organization}/{aggregate-id}</c>.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    [Theory]
    [MemberData(nameof(RelayedEventFixture.All), MemberType = typeof(RelayedEventFixture))]
    public void GivenFixtureWhenMappingItsStreamThenTheProvidersMapperAgrees(string fixture)
    {
        var (relayedEvent, row) = RelayedEventFixture.Load(fixture);

        var streamId = RelayedEventCloudEvents.GetStreamId(relayedEvent, TypePrefix);

        var expected = StreamId.Create(
            Text(row, "type")[TypePrefix.Length..],
            $"{Text(row, "organization")}/{Text(row, "aggregate_id")}");
        Assert.Equal(expected, streamId);
        Assert.Equal(
            new DefaultCloudEventStreamIdMapper(TypePrefix).GetStreamId(RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix)),
            streamId);
    }

    private static string Text(System.Text.Json.JsonElement row, string column) =>
        OptionalText(row, column) ?? throw new InvalidOperationException($"The fixture has no {column}.");

    private static string? OptionalText(System.Text.Json.JsonElement row, string column) =>
        row.GetProperty(column).GetString();

    private static DateTimeOffset Time(System.Text.Json.JsonElement row, string column) =>
        DateTimeOffset.Parse(Text(row, column), CultureInfo.InvariantCulture, DateTimeStyles.None);
}
