// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated System.Text.Json metadata of every <c>sales.order</c> event shape, current and old, and of
/// its state, for snapshots.
/// </summary>
/// <remarks>
/// <para>
/// It respects required constructor parameters and nullable annotations, so a stored event that misses a required
/// value fails to read instead of reading with defaults. An optional parameter, added in a minor, may be missing.
/// </para>
/// <para>
/// There's no naming policy: every event property names its stored name with <c>JsonPropertyName</c>, so renaming a
/// property never changes stored data. A <see langword="null"/> is left out, and an enum is written as its name.
/// </para>
/// </remarks>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(OrderPlacedV1))]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(OrderLineAdded))]
[JsonSerializable(typeof(SalesOrderState))]
public sealed partial class SalesOrderJson : JsonSerializerContext;
