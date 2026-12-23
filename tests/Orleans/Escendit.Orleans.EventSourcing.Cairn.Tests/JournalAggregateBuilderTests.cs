// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using System.Text.Json.Serialization.Metadata;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;
using Xunit;

/// <summary>
/// Tests <see cref="JournalAggregateBuilder"/>: what it records, and the arguments it rejects at once.
/// </summary>
public class JournalAggregateBuilderTests
{
    private const string PlacedType = "com.example.sales.order.placed.v2";
    private const string PlacedSchema = "https://example.com/schemas/sales/order/placed/v2.1.json";

    /// <summary>
    /// Gets <c>type</c> values that aren't a CloudEvent type ending in a major.
    /// </summary>
    /// <value>The malformed types.</value>
    public static TheoryData<string> MalformedTypes { get; } =
    [
        string.Empty,
        " ",
        "com.example.sales.order.placed",
        "com.example.sales.order.placed.v0",
        "com.example.sales order.placed.v2",
        "com.example.sales.order.placed.v2 ",
        "com.example.sales\0order.placed.v2",
        "com.example.sales\uD800order.placed.v2",
    ];

    /// <summary>
    /// Gets <c>dataschema</c> values that aren't an absolute URI without white space.
    /// </summary>
    /// <value>The malformed schemas.</value>
    public static TheoryData<string> MalformedDataSchemas { get; } =
    [
        string.Empty,
        " ",
        "schemas/sales/order/placed/v2.1.json",
        "/schemas/sales/order/placed/v2.1.json",
        "https://example.com/schemas/sales/order/placed v2.1.json",
        "https://example.com/schemas/sales/order/placed/v2.1.json\0",
        "https://example.com/schemas/sales/order/placed/v2.1\uDC00.json",
        "https://example.com/schemas/sales/order/placed/v2.1.json\uD800",
    ];

    /// <summary>
    /// A <c>type</c> may hold any script, including characters outside the Basic Multilingual Plane, written as a
    /// surrogate pair: only a lone surrogate has no UTF-8 form.
    /// </summary>
    [Fact]
    public void GivenATypeWithASurrogatePairWhenRegisteringAnEventThenRecordsIt()
    {
        const string Type = "com.example.sales.\uD83D\uDCE6order.placed.v2";
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        builder.WithEvent(SalesOrderJson.Default.OrderPlaced, Type, PlacedSchema);

        Assert.Equal(Type, Assert.Single(builder.Build().Events).EventType);
    }

    /// <summary>
    /// The builder records the grain it was created for.
    /// </summary>
    [Fact]
    public void GivenAGrainTypeWhenBuildingThenTheRegistrationIsForThatGrain()
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        var registration = builder.Build();

        Assert.Equal(typeof(JournalAggregateBuilderTests), registration.GrainType);
    }

    /// <summary>
    /// <c>WithEvent</c> records the event's CLR type, its stored <c>type</c>, and its <c>dataschema</c>.
    /// </summary>
    [Fact]
    public void GivenAnEventWhenRegisteringThenRecordsItsTypeAndSchema()
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        builder.WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedType, PlacedSchema);

        var @event = Assert.Single(builder.Build().Events);
        Assert.Equal(
            (typeof(OrderPlaced), PlacedType, PlacedSchema),
            (@event.ClrType, @event.EventType, @event.DataSchema));
    }

    /// <summary>
    /// <c>WithUpcaster</c> records the step's source and target CLR types.
    /// </summary>
    [Fact]
    public void GivenAnUpcasterWhenRegisteringThenRecordsItsSourceAndTarget()
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        builder.WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2);

        var upcaster = Assert.Single(builder.Build().Upcasters);
        Assert.Equal((typeof(OrderPlacedV1), typeof(OrderPlaced)), (upcaster.From, upcaster.To));
    }

    /// <summary>
    /// <c>WithEvent</c> and <c>WithUpcaster</c> return the builder, so calls chain.
    /// </summary>
    [Fact]
    public void GivenABuilderWhenRegisteringThenReturnsTheSameBuilder()
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        var afterEvent = builder.WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedType, PlacedSchema);
        var afterUpcast = builder.WithUpcaster<OrderPlacedV1, OrderPlaced>(
            SalesOrderJson.Default.OrderPlacedV1,
            SalesOrderUpcasters.ToV2);

        Assert.Same(builder, afterEvent);
        Assert.Same(builder, afterUpcast);
    }

    /// <summary>
    /// A malformed <c>type</c> is rejected at the call, naming the argument.
    /// </summary>
    /// <param name="type">The malformed type.</param>
    [Theory]
    [MemberData(nameof(MalformedTypes))]
    public void GivenAMalformedTypeWhenRegisteringAnEventThenThrowsArgumentException(string type)
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        var exception = Assert.ThrowsAny<ArgumentException>(
            () => builder.WithEvent(SalesOrderJson.Default.OrderPlaced, type, PlacedSchema));

        Assert.Equal("type", exception.ParamName);
    }

    /// <summary>
    /// A malformed <c>dataschema</c> is rejected at the call, naming the argument.
    /// </summary>
    /// <param name="dataschema">The malformed schema.</param>
    [Theory]
    [MemberData(nameof(MalformedDataSchemas))]
    public void GivenAMalformedDataSchemaWhenRegisteringAnEventThenThrowsArgumentException(string dataschema)
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        var exception = Assert.ThrowsAny<ArgumentException>(
            () => builder.WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedType, dataschema));

        Assert.Equal("dataschema", exception.ParamName);
    }

    /// <summary>
    /// A null argument to <c>WithEvent</c> throws <see cref="ArgumentNullException"/>, naming it.
    /// </summary>
    /// <param name="argument">The argument that's null.</param>
    [Theory]
    [InlineData("typeInfo")]
    [InlineData("type")]
    [InlineData("dataschema")]
    public void GivenANullArgumentWhenRegisteringAnEventThenThrowsArgumentNullException(string argument)
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));

        var exception = Assert.Throws<ArgumentNullException>(() => builder.WithEvent(
            argument == "typeInfo" ? null! : SalesOrderJson.Default.OrderPlaced,
            argument == "type" ? null! : PlacedType,
            argument == "dataschema" ? null! : PlacedSchema));

        Assert.Equal(argument, exception.ParamName);
    }

    /// <summary>
    /// A null argument to <c>WithUpcaster</c> throws <see cref="ArgumentNullException"/>, naming it.
    /// </summary>
    /// <param name="argument">The argument that's null.</param>
    [Theory]
    [InlineData("typeInfo")]
    [InlineData("upcast")]
    public void GivenANullArgumentWhenRegisteringAnUpcasterThenThrowsArgumentNullException(string argument)
    {
        var builder = new JournalAggregateBuilder(typeof(JournalAggregateBuilderTests));
        JsonTypeInfo<OrderPlacedV1>? typeInfo = argument == "typeInfo" ? null : SalesOrderJson.Default.OrderPlacedV1;
        Func<OrderPlacedV1, OrderPlaced>? upcast = argument == "upcast" ? null : SalesOrderUpcasters.ToV2;

        var exception = Assert.Throws<ArgumentNullException>(() => builder.WithUpcaster(typeInfo!, upcast!));

        Assert.Equal(argument, exception.ParamName);
    }
}
