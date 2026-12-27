// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A change to one of the order's lines: the middle level of the hierarchy, never registered. Its state takes every line
/// event through one <c>Apply</c> for this type.
/// </summary>
/// <param name="Sku">The stock-keeping unit.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.line")]
public abstract record StampedLineEvent([property: Id(0), JsonPropertyName("sku")] string Sku) : StampedEvent;
