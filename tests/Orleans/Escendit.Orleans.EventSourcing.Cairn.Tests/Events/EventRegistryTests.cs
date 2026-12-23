// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events;

using System.Text;
using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Events;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;
using Escendit.Orleans.EventSourcing.Cairn.Tests.Sales;
using Xunit;

/// <summary>
/// Tests <see cref="EventRegistry"/>: writing an event as it's stored, and reading a stored one back in its current
/// shape. The committed fixtures are read in <c>SalesOrderUpcastersTests</c> and <c>SalesOrderStateTests</c>.
/// </summary>
public class EventRegistryTests
{
    /// <summary>
    /// An event is stored with its registered type and dataschema, and the bytes of its source-generated metadata.
    /// </summary>
    [Fact]
    public void GivenARegisteredEventWhenSerializingThenUsesItsTypeSchemaAndJsonTypeInfo()
    {
        var registry = SalesOrderRegistrations.Registry();
        var placed = new OrderPlaced(10.5m, "CHF", "po-0001");

        var serialized = registry.Serialize(placed);

        Assert.Equal(SalesOrderRegistration.PlacedType, serialized.Type);
        Assert.Equal(SalesOrderRegistration.PlacedSchema, serialized.DataSchema);
        Assert.Equal(
            JsonSerializer.SerializeToUtf8Bytes(placed, SalesOrderJson.Default.OrderPlaced),
            serialized.Data.ToArray());
    }

    /// <summary>
    /// The sample writes the exact stored text: each property under its explicit name, and a <see langword="null"/>
    /// optional property left out, as an older minor would store it.
    /// </summary>
    /// <param name="reference">The optional reference.</param>
    /// <param name="expected">The stored text.</param>
    [Theory]
    [InlineData(null, """{"amount":10.5,"currency":"CHF"}""")]
    [InlineData("po-0001", """{"amount":10.5,"currency":"CHF","reference":"po-0001"}""")]
    public void GivenTheSampleEventWhenSerializingThenWritesItsExplicitNamesWithoutNulls(string? reference, string expected)
    {
        var registry = SalesOrderRegistrations.Registry();

        var serialized = registry.Serialize(new OrderPlaced(10.5m, "CHF", reference));

        Assert.Equal(expected, Encoding.UTF8.GetString(serialized.Data.Span));
    }

    /// <summary>
    /// A serialized current event reads back equal.
    /// </summary>
    [Fact]
    public void GivenASerializedEventWhenDeserializingThenReturnsAnEqualEvent()
    {
        var registry = SalesOrderRegistrations.Registry();
        var line = new OrderLineAdded("sku-002", 4);
        var serialized = registry.Serialize(line);

        var read = registry.Deserialize(serialized.Type, serialized.Data);

        Assert.Equal(line, read);
    }

    /// <summary>
    /// A stored older major reads as its upcast current shape.
    /// </summary>
    [Fact]
    public void GivenAnOlderMajorWhenDeserializingThenReturnsTheUpcastEvent()
    {
        var registry = SalesOrderRegistrations.Registry();

        var read = registry.Deserialize("com.example.sales.order.placed.v1", Utf8("""{"amount":5.25}"""));

        Assert.Equal(new OrderPlaced(5.25m, SalesOrderUpcasters.DefaultCurrency), read);
    }

    /// <summary>
    /// Every older major of a three-major event reads through its chain to the current shape, whatever order the
    /// upcasters were registered in: v1 takes both steps, v2 the last one.
    /// </summary>
    [Fact]
    public void GivenAThreeMajorChainWhenDeserializingEachMajorThenReturnsTheCurrentShape()
    {
        const string Lit = "com.example.catalog.lamp.lit";
        var registration = SalesOrderRegistrations.Build<LampGrain>(aggregate => aggregate
            .WithUpcaster<LampLitV1, LampLitV2>(LampJson.Default.LampLitV1, v1 => new LampLitV2(v1.Brightness, "white"))
            .WithEvent(LampJson.Default.LampLit, $"{Lit}.v3", "https://example.com/schemas/catalog/lamp/lit/v3.0.json")
            .WithUpcaster<LampLitV2, LampLit>(LampJson.Default.LampLitV2, v2 => new LampLit(v2.Brightness, v2.Colour, "hall")));
        Assert.Empty(JournalAggregateChecks.Check([registration]));
        var registry = EventRegistry.Create("catalog.lamp", registration);

        Assert.Equal(new LampLit(40, "white", "hall"), registry.Deserialize($"{Lit}.v1", Utf8("""{"brightness":40}""")));
        Assert.Equal(
            new LampLit(60, "amber", "hall"),
            registry.Deserialize($"{Lit}.v2", Utf8("""{"brightness":60,"colour":"amber"}""")));
        Assert.Equal(
            new LampLit(80, "blue", "study"),
            registry.Deserialize($"{Lit}.v3", Utf8("""{"brightness":80,"colour":"blue","room":"study"}""")));
    }

    /// <summary>
    /// An event whose CLR type isn't registered as a current shape can't be written, even if it's an older major.
    /// </summary>
    [Fact]
    public void GivenAnOlderMajorEventWhenSerializingThenThrowsInvalidOperationException()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(() => registry.Serialize(new OrderPlacedV1(1m)));

        Assert.Contains(typeof(OrderPlacedV1).FullName!, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stored type that isn't registered can't be read; the error names it and the aggregate type.
    /// </summary>
    [Fact]
    public void GivenAnUnknownTypeWhenDeserializingThenThrowsNamingTheTypeAndAggregate()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize("com.example.sales.order.cancelled.v1", Utf8("{}")));

        Assert.Contains("'com.example.sales.order.cancelled.v1'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'sales.order'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A stored major newer than the current one, written by a newer build, can't be read.
    /// </summary>
    [Fact]
    public void GivenANewerMajorWhenDeserializingThenThrowsNamingTheCurrentMajor()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize("com.example.sales.order.placed.v3", Utf8("{}")));

        Assert.Contains("newer than the current v2", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A registered event always has data, so a stored event without it can't be read.
    /// </summary>
    [Fact]
    public void GivenNoDataWhenDeserializingThenThrowsInvalidOperationException()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize(SalesOrderRegistration.PlacedType, null));

        Assert.Contains("no data", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Data that's the JSON <c>null</c> isn't an event.
    /// </summary>
    [Fact]
    public void GivenJsonNullWhenDeserializingThenThrowsInvalidOperationException()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize(SalesOrderRegistration.PlacedType, Utf8("null")));

        Assert.Contains("null", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Data that isn't valid JSON for the type fails with the JSON error inside.
    /// </summary>
    [Fact]
    public void GivenMalformedDataWhenDeserializingThenThrowsWithTheJsonException()
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize(SalesOrderRegistration.PlacedType, Utf8("{\"amount\":")));

        Assert.IsType<JsonException>(exception.InnerException, exactMatch: false);
    }

    /// <summary>
    /// Stored data that's missing a required property, or holds <see langword="null"/> for a non-nullable one, is
    /// rejected, not read with defaults: the sample's metadata respects required constructor parameters and nullable
    /// annotations. An optional property, added in a minor, may still be missing.
    /// </summary>
    /// <param name="json">The stored data.</param>
    [Theory]
    [InlineData("""{"amount":1.5}""")]
    [InlineData("""{"currency":"CHF"}""")]
    [InlineData("""{"amount":1.5,"currency":null}""")]
    public void GivenDataMissingARequiredValueWhenDeserializingThenThrowsWithTheJsonException(string json)
    {
        var registry = SalesOrderRegistrations.Registry();

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize(SalesOrderRegistration.PlacedType, Utf8(json)));

        Assert.IsType<JsonException>(exception.InnerException, exactMatch: false);
    }

    /// <summary>
    /// An upcaster that throws is reported with the stored type, and its exception inside.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterThatThrowsWhenDeserializingThenThrowsWithItsException()
    {
        var failure = new FormatException("The amount is out of range.");
        var registry = SalesOrderRegistrations.Registry(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, _ => throw failure));

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize("com.example.sales.order.placed.v1", Utf8("""{"amount":1}""")));

        Assert.Same(failure, exception.InnerException);
        Assert.Contains("'com.example.sales.order.placed.v1'", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An upcaster that returns <see langword="null"/> produced no event.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterThatReturnsNullWhenDeserializingThenThrowsInvalidOperationException()
    {
        var registry = SalesOrderRegistrations.Registry(aggregate => aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, SalesOrderRegistration.PlacedType, SalesOrderRegistration.PlacedSchema)
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, _ => null!));

        var exception = Assert.Throws<InvalidOperationException>(
            () => registry.Deserialize("com.example.sales.order.placed.v1", Utf8("""{"amount":1}""")));

        Assert.Contains("null", exception.Message, StringComparison.Ordinal);
    }

    private static ReadOnlyMemory<byte> Utf8(string json) => Encoding.UTF8.GetBytes(json);
}
