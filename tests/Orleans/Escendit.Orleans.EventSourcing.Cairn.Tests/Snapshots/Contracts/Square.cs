// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// A square.
/// </summary>
internal sealed class Square : IShapeWithSquare
{
    /// <summary>
    /// Gets or sets the side.
    /// </summary>
    /// <value>The side.</value>
    [JsonPropertyName("side")]
    public double Side { get; set; }
}
