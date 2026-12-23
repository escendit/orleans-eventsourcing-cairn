// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Snapshots.Contracts;

using System.Text.Json.Serialization;

/// <summary>
/// <see cref="PriorityState"/> with its priority renumbered.
/// </summary>
internal sealed class RenumberedPriorityState
{
    /// <summary>
    /// Gets or sets the priority.
    /// </summary>
    /// <value>The priority.</value>
    [JsonPropertyName("priority")]
    public RenumberedPriority Priority { get; set; }
}
