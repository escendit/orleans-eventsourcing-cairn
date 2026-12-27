// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// A note was added to the order. Its state takes it without its envelope.
/// </summary>
/// <param name="Note">The note.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.noted")]
public sealed record StampedOrderNoted([property: Id(0), JsonPropertyName("note")] string Note) : StampedEvent;
