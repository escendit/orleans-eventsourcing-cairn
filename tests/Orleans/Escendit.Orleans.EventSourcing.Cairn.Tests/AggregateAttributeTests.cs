// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests;

using Xunit;

/// <summary>
/// Tests <see cref="AggregateAttribute"/>.
/// </summary>
public class AggregateAttributeTests
{
    /// <summary>
    /// The attribute keeps the aggregate type it's given.
    /// </summary>
    [Fact]
    public void GivenAnAggregateTypeWhenConstructingThenNameIsTheAggregateType()
    {
        var attribute = new AggregateAttribute("sales.order");

        Assert.Equal("sales.order", attribute.Name);
    }
}
