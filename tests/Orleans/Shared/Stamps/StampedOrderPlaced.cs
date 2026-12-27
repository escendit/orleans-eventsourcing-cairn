// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;
using global::Orleans;

/// <summary>
/// The order was placed. Its state takes it in its envelope.
/// </summary>
/// <param name="Amount">The amount.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.placed")]
public sealed record StampedOrderPlaced([property: Id(0), JsonPropertyName("amount")] decimal Amount) : StampedEvent;
