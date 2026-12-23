// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated JSON of every <c>bench.ledger</c> event, current and older, as stored events are written.
/// </summary>
[JsonSourceGenerationOptions(
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(Posted))]
[JsonSerializable(typeof(NotedV1))]
[JsonSerializable(typeof(Noted))]
[JsonSerializable(typeof(MovedV1))]
[JsonSerializable(typeof(MovedV2))]
[JsonSerializable(typeof(MovedV3))]
[JsonSerializable(typeof(Moved))]
[JsonSerializable(typeof(LedgerState))]
public sealed partial class LedgerJson : JsonSerializerContext;
