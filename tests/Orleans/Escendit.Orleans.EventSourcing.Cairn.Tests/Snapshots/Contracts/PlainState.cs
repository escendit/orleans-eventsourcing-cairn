// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// A state with a name and a count: the contract the others are compared to.
/// </summary>
internal sealed class PlainState
{
    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    /// <value>The name.</value>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the count.
    /// </summary>
    /// <value>The count.</value>
    [JsonPropertyName("count")]
    public int Count { get; set; }
}
