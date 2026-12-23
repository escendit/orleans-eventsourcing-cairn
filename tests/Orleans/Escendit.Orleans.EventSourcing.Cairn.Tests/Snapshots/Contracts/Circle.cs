// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// A circle.
/// </summary>
internal sealed class Circle : IShape, IShapeWithSquare, IShapeRenamed
{
    /// <summary>
    /// Gets or sets the radius.
    /// </summary>
    /// <value>The radius.</value>
    [JsonPropertyName("radius")]
    public double Radius { get; set; }
}
