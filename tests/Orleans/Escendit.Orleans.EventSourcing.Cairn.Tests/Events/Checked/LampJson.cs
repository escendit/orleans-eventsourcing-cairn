// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Events.Checked;

using System.Text.Json.Serialization;

/// <summary>
/// The source-generated System.Text.Json metadata of the <c>catalog.lamp</c> events, current and old.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LampLit))]
[JsonSerializable(typeof(LampLitV2))]
[JsonSerializable(typeof(LampLitV1))]
public sealed partial class LampJson : JsonSerializerContext;
