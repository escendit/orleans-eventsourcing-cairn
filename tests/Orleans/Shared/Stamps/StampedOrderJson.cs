// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated JSON of the <c>sales.stamped-order</c> events and state.
/// </summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(StampedOrderPlaced))]
[JsonSerializable(typeof(StampedOrderNoted))]
[JsonSerializable(typeof(StampedLineAdded))]
[JsonSerializable(typeof(StampedLineRemoved))]
[JsonSerializable(typeof(StampedOrderState))]
public sealed partial class StampedOrderJson : JsonSerializerContext;
