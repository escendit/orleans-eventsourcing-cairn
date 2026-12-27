// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A line was added to the order: two levels below the event base type.
/// </summary>
/// <param name="Sku">The stock-keeping unit.</param>
/// <param name="Quantity">The quantity.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.line-added")]
public sealed record StampedLineAdded(
    string Sku,
    [property: Id(1), JsonPropertyName("quantity")] int Quantity) : StampedLineEvent(Sku);
