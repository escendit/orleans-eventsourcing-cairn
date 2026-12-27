// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using global::Orleans;

/// <summary>
/// A line was removed from the order: two levels below the event base type.
/// </summary>
/// <param name="Sku">The stock-keeping unit.</param>
[GenerateSerializer]
[Alias("cairn.testing.stamps.line-removed")]
public sealed record StampedLineRemoved(string Sku) : StampedLineEvent(Sku);
