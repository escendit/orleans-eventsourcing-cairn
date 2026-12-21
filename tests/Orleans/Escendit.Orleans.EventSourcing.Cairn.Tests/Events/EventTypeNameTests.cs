// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events;

using Escendit.Orleans.EventSourcing.Cairn.Events;
using Xunit;

/// <summary>
/// Tests <see cref="EventTypeName"/>: a CloudEvent <c>type</c> split into its name and its major.
/// </summary>
public class EventTypeNameTests
{
    /// <summary>
    /// A type that ends in <c>.v&lt;major&gt;</c> parses into its name and major.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <param name="name">The expected name.</param>
    /// <param name="major">The expected major.</param>
    [Theory]
    [InlineData("com.example.sales.order.placed.v2", "com.example.sales.order.placed", 2)]
    [InlineData("com.example.sales.order.line-added.v1", "com.example.sales.order.line-added", 1)]
    [InlineData("placed.v10", "placed", 10)]
    public void GivenAVersionedTypeWhenParsingThenReturnsItsNameAndMajor(string type, string name, int major)
    {
        var parsed = EventTypeName.TryParse(type, out var typeName);

        Assert.True(parsed);
        Assert.Equal(new EventTypeName(name, major), typeName);
    }

    /// <summary>
    /// A type without a valid trailing <c>.v&lt;major&gt;</c>, or without a name before it, doesn't parse.
    /// </summary>
    /// <param name="type">The type.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("com.example.sales.order.placed")]
    [InlineData("com.example.sales.order.placed.v")]
    [InlineData("com.example.sales.order.placed.v0")]
    [InlineData("com.example.sales.order.placed.v01")]
    [InlineData("com.example.sales.order.placed.V1")]
    [InlineData("com.example.sales.order.placed.v1x")]
    [InlineData("com.example.sales.order.placed.v-1")]
    [InlineData("com.example.sales.order.placed.v99999999999")]
    [InlineData("com.example.sales.order.placedv1")]
    [InlineData(".v1")]
    [InlineData("v1")]
    [InlineData("com.example.sales.order..v1")]
    public void GivenAnUnversionedTypeWhenParsingThenFails(string? type)
    {
        var parsed = EventTypeName.TryParse(type, out var typeName);

        Assert.False(parsed);
        Assert.Null(typeName);
    }

    /// <summary>
    /// A parsed type formats back to the same text.
    /// </summary>
    [Fact]
    public void GivenAParsedTypeWhenFormattingThenReturnsTheSameType()
    {
        Assert.True(EventTypeName.TryParse("com.example.sales.order.placed.v2", out var typeName));

        var formatted = typeName.Value.ToString();

        Assert.Equal("com.example.sales.order.placed.v2", formatted);
    }

    /// <summary>
    /// Above major 1, the previous major is the same name, one major lower.
    /// </summary>
    [Fact]
    public void GivenMajorThreeWhenTakingThePreviousThenReturnsMajorTwo()
    {
        var typeName = new EventTypeName("com.example.sales.order.placed", 3);

        var previous = typeName.Previous;

        Assert.Equal(new EventTypeName("com.example.sales.order.placed", 2), previous);
    }

    /// <summary>
    /// Major 1 has no previous major.
    /// </summary>
    [Fact]
    public void GivenMajorOneWhenTakingThePreviousThenReturnsNull()
    {
        var typeName = new EventTypeName("com.example.sales.order.placed", 1);

        var previous = typeName.Previous;

        Assert.Null(previous);
    }
}
