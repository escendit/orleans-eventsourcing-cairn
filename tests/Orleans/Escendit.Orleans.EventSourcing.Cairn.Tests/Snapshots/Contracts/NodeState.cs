// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// A state that reaches itself, with a list of its children.
/// </summary>
internal sealed class NodeState
{
    /// <summary>
    /// Gets or sets the next node.
    /// </summary>
    /// <value>The next node, or <see langword="null"/>.</value>
    [JsonPropertyName("next")]
    public NodeState? Next { get; set; }

    /// <summary>
    /// Gets the children.
    /// </summary>
    /// <value>The children.</value>
    [JsonPropertyName("children")]
    public List<NodeState> Children { get; } = [];
}
