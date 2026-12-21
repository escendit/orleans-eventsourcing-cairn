// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated System.Text.Json metadata of every <c>sales.order</c> event shape, current and old.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(OrderPlacedV1))]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(OrderLineAdded))]
public sealed partial class SalesOrderJson : JsonSerializerContext;
