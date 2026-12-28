// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests;

using CloudNative.CloudEvents;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fixtures;
using Escendit.Orleans.Streaming.Nats.Mapping;
using Xunit;

/// <summary>
/// Tests the check of a relayed event against the NATS stream provider's rules, before it's published: an event the
/// provider can never accept is caught with a named reason, and an event it accepts never is (ADR 0012).
/// </summary>
public class RelayedEventNatsCheckTests
{
    private const string TypePrefix = RelayedEventFixture.TypePrefix;

    /// <summary>
    /// Gets values that aren't one NATS subject token: empty, or with a <c>.</c>, <c>*</c>, <c>&gt;</c>, white space,
    /// or an invisible format character.
    /// </summary>
    /// <value>The values.</value>
    public static TheoryData<string> InvalidTokens =>
        [string.Empty, "order.01", "order*", "order>", "order 01", "order\t01", "order\u200B01", "order\uFEFF01", "order\u202E01"];

    /// <summary>
    /// Gets types the provider can never publish: another prefix, too few or too many tokens, a major that isn't
    /// <c>v</c> and a number without leading zeros, or a token that isn't a subject token or holds a <c>/</c>.
    /// </summary>
    /// <value>The types.</value>
    public static TheoryData<string> InvalidTypes =>
        [
            "org.example.sales.order.placed.v1",
            "com.example.order.placed.v1",
            "com.example.sales.order.line.added.v1",
            "com.example.sales.order.placed",
            "com.example.sales.order.placed.1",
            "com.example.sales.order.placed.v01",
            "com.example.sales.order.placed.vx",
            "com.example.sales.order.placed.v",
            "com.example.sales..placed.v1",
            "com.example.sales.order.pla*ced.v1",
            "com.example.sales.or der.placed.v1",
            "com.example.sales/eu.order.placed.v1",
        ];

    /// <summary>
    /// Gets aggregate ids, organizations, and types the provider accepts.
    /// </summary>
    /// <value>The organization, the aggregate id, and the type.</value>
    public static TheoryData<string, string, string> ValidEvents => new()
    {
        { "org-01", "order-12345", "com.example.sales.order.placed.v1" },
        { "org-01", "order/12345", "com.example.sales.order.placed.v1" },
        { "org_01", "Bestellung-ä-01", "com.example.sales.order.line-added.v12" },
        { "ORG01", "a", "com.example.sales.order.placed.v0" },
    };

    /// <summary>
    /// An event the provider accepts passes the check, and the provider's own mapper maps it.
    /// </summary>
    /// <param name="organization">The organization.</param>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="type">The type.</param>
    [Theory]
    [MemberData(nameof(ValidEvents))]
    public void GivenEventTheProviderAcceptsWhenCheckingThenItPasses(string organization, string aggregateId, string type)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Organization = organization, Subject = aggregateId, Type = type };

        Assert.Null(RelayedEventNatsCheck.Find(relayedEvent, TypePrefix));
        _ = new DefaultCloudEventStreamIdMapper(TypePrefix).GetStreamId(RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix));
    }

    /// <summary>
    /// Every committed fixture passes the check.
    /// </summary>
    /// <param name="fixture">The fixture.</param>
    [Theory]
    [MemberData(nameof(RelayedEventFixture.All), MemberType = typeof(RelayedEventFixture))]
    public void GivenFixtureWhenCheckingThenItPasses(string fixture)
    {
        var (relayedEvent, _) = RelayedEventFixture.Load(fixture);

        Assert.Null(RelayedEventNatsCheck.Find(relayedEvent, TypePrefix));
    }

    /// <summary>
    /// An aggregate id that isn't one subject token is caught, as the provider's mapper rejects it.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public void GivenAggregateIdThatIsNoSubjectTokenWhenCheckingThenItIsCaught(string aggregateId)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Subject = aggregateId };

        AssertCaught(relayedEvent, "subject");
    }

    /// <summary>
    /// An organization that isn't one subject token is caught, as the provider's mapper rejects it.
    /// </summary>
    /// <param name="organization">The organization.</param>
    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public void GivenOrganizationThatIsNoSubjectTokenWhenCheckingThenItIsCaught(string organization)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Organization = organization };

        AssertCaught(relayedEvent, "organization");
    }

    /// <summary>
    /// An organization with a <c>/</c> is caught: the stream key would split in the wrong place.
    /// </summary>
    [Fact]
    public void GivenOrganizationWithSlashWhenCheckingThenItIsCaught()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Organization = "org/01" };

        AssertCaught(relayedEvent, "organization");
    }

    /// <summary>
    /// A type the provider can never publish is caught, as the provider's mapper rejects it.
    /// </summary>
    /// <param name="type">The type.</param>
    [Theory]
    [MemberData(nameof(InvalidTypes))]
    public void GivenTypeTheProviderRejectsWhenCheckingThenItIsCaught(string type)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Type = type };

        AssertCaught(relayedEvent, "type");
    }

    /// <summary>
    /// An event without a <c>dataschema</c>, which the provider requires and Cairn doesn't, is caught.
    /// </summary>
    [Fact]
    public void GivenEventWithoutDataSchemaWhenCheckingThenItIsCaught()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { DataSchema = null };

        Assert.Equal("dataschema", RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// A <c>dataschema</c> that isn't an absolute URI is caught.
    /// </summary>
    /// <param name="dataSchema">The dataschema.</param>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("schemas/placed/v1.0.json")]
    public void GivenDataSchemaThatIsNoAbsoluteUriWhenCheckingThenItIsCaught(string dataSchema)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { DataSchema = dataSchema };

        Assert.Equal("dataschema", RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// A blank <c>source</c> or <c>datacontenttype</c>, which the provider requires, is caught.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    [Theory]
    [InlineData("source")]
    [InlineData("datacontenttype")]
    public void GivenBlankRequiredAttributeWhenCheckingThenItIsCaught(string attribute)
    {
        var relayedEvent = attribute switch
        {
            "source" => RelayedEventFixture.Valid() with { Source = " " },
            _ => RelayedEventFixture.Valid() with { DataContentType = " " },
        };

        Assert.Equal(attribute, RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// An optional attribute that's set must not be blank: the provider rejects a blank one.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    [Theory]
    [InlineData("partitionkey")]
    [InlineData("dataref")]
    [InlineData("tracestate")]
    [InlineData("authtype")]
    [InlineData("authid")]
    public void GivenBlankOptionalAttributeWhenCheckingThenItIsCaught(string attribute)
    {
        var valid = RelayedEventFixture.Valid();
        var relayedEvent = attribute switch
        {
            "partitionkey" => valid with { PartitionKey = " " },
            "dataref" => valid with { DataRef = " " },
            "tracestate" => valid with { TraceState = " " },
            "authtype" => valid with { AuthType = " " },
            _ => valid with { AuthId = " " },
        };

        Assert.Equal(attribute, RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// A <c>traceparent</c> that isn't <c>{version}-{trace-id}-{parent-id}-{flags}</c> is caught.
    /// </summary>
    /// <param name="traceParent">The traceparent.</param>
    [Theory]
    [InlineData("")]
    [InlineData("not-a-traceparent")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7")]
    [InlineData("00_4bf92f3577b34da6a3ce929d0e0e4736_00f067aa0ba902b7_01")]
    [InlineData("00-4BF92F3577B34DA6A3CE929D0E0E4736-00F067AA0BA902B7-01")]
    [InlineData("00-00000000000000000000000000000000-00f067aa0ba902b7-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-0000000000000000-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01-extra")]
    [InlineData("ff-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("01-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("00-zzf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-zz")]
    public void GivenMalformedTraceParentWhenCheckingThenItIsCaught(string traceParent)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { TraceParent = traceParent };

        Assert.Equal("traceparent", RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// A W3C <c>traceparent</c> of version <c>00</c>, in lower-case hex, with ids that aren't all zeros, passes.
    /// </summary>
    /// <param name="traceParent">The traceparent.</param>
    [Theory]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01")]
    [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-00")]
    public void GivenW3CTraceParentWhenCheckingThenItPasses(string traceParent)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { TraceParent = traceParent };

        Assert.Null(RelayedEventNatsCheck.Find(relayedEvent, TypePrefix));
    }

    /// <summary>
    /// A <c>datacontenttype</c> that isn't an RFC 2046 media type, which the CloudEvents SDK can't hold, is caught.
    /// </summary>
    /// <param name="dataContentType">The data content type.</param>
    [Theory]
    [InlineData("json")]
    [InlineData("application/")]
    [InlineData("application/json; charset")]
    public void GivenDataContentTypeThatIsNoMediaTypeWhenCheckingThenItIsCaught(string dataContentType)
    {
        var relayedEvent = RelayedEventFixture.Valid() with { DataContentType = dataContentType };

        Assert.Equal("datacontenttype", RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
    }

    /// <summary>
    /// What's caught names the event's id and the attribute, and never the organization or the aggregate id, which
    /// telemetry and logs never carry.
    /// </summary>
    [Fact]
    public void GivenCaughtEventWhenReadingTheMessageThenItNamesNoOrganizationOrAggregateId()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Organization = "tenant-secret", Subject = "order.secret" };

        var caught = RelayedEventNatsCheck.Find(relayedEvent, TypePrefix);

        Assert.NotNull(caught);
        Assert.Equal(relayedEvent.Id, caught.EventId);
        Assert.Contains(relayedEvent.Id.ToString(), caught.Message, StringComparison.Ordinal);
        Assert.Contains("'subject'", caught.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", caught.Message, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(caught.Reason));
    }

    /// <summary>
    /// Mapping an event the provider can never accept throws what the check finds, instead of a CloudEvent that would
    /// stop the partition.
    /// </summary>
    [Fact]
    public void GivenEventTheProviderRejectsWhenMappingThenThrows()
    {
        var relayedEvent = RelayedEventFixture.Valid() with { Type = "com.example.sales.order.line.added.v1" };

        var exception = Assert.Throws<RelayedEventNotPublishableException>(
            () => RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix));

        Assert.Equal("type", exception.AttributeName);
        Assert.Throws<RelayedEventNotPublishableException>(
            () => RelayedEventCloudEvents.DefaultPartitionKey(relayedEvent, TypePrefix));
        Assert.Throws<RelayedEventNotPublishableException>(
            () => RelayedEventCloudEvents.GetStreamId(relayedEvent, TypePrefix));
    }

    /// <summary>
    /// A control character in any string attribute is caught: the CloudEvents SDK can't hold it, so the event could
    /// never become the provider's CloudEvent.
    /// </summary>
    /// <param name="attribute">The attribute.</param>
    [Theory]
    [InlineData("subject")]
    [InlineData("partitionkey")]
    [InlineData("tracestate")]
    [InlineData("authtype")]
    [InlineData("authid")]
    public void GivenControlCharacterInAttributeWhenCheckingThenItIsCaught(string attribute)
    {
        var valid = RelayedEventFixture.Valid();
        var relayedEvent = attribute switch
        {
            "subject" => valid with { Subject = "order\u007F01" },
            "partitionkey" => valid with { PartitionKey = "org-01\u0000" },
            "tracestate" => valid with { TraceState = "vendor=\u0085" },
            "authtype" => valid with { AuthType = "app\u001Fuser" },
            _ => valid with { AuthId = "user\u009F01" },
        };

        Assert.Equal(attribute, RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
        Assert.Throws<RelayedEventNotPublishableException>(() => RelayedEventCloudEvents.ToCloudEvent(relayedEvent, TypePrefix));
    }

    // The check catches the event, and the provider's own mapper rejects it too, or the CloudEvents SDK can't even
    // hold it: the check is never stricter than the provider on what they both check.
    private static void AssertCaught(RelayedEvent relayedEvent, string attribute)
    {
        Assert.Equal(attribute, RelayedEventNatsCheck.Find(relayedEvent, TypePrefix)?.AttributeName);
        Assert.ThrowsAny<ArgumentException>(() =>
        {
            var cloudEvent = new CloudEvent
            {
                Id = "1",
                Type = relayedEvent.Type,
                Subject = relayedEvent.Subject,
            };
            cloudEvent[CloudEventAttribute.CreateExtension("organization", CloudEventAttributeType.String)] =
                relayedEvent.Organization;
            return new DefaultCloudEventStreamIdMapper(TypePrefix).GetStreamId(cloudEvent);
        });
    }
}
