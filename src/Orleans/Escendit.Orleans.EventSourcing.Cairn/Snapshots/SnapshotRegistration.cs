// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Snapshots;

using System.Text.Json.Serialization.Metadata;

/// <summary>
/// What one grain's <c>WithSnapshots</c> configured, as given: built into its <see cref="SnapshotSettings"/> when the
/// silo starts.
/// </summary>
/// <param name="StateType">The state's CLR type, which the grain's <c>TState</c> must be.</param>
/// <param name="StateVersion">The state's version, from 1, which the grain author raises when <c>Apply</c> changes.</param>
/// <param name="Every">How many events past its last snapshot an activation takes another, from 1.</param>
/// <param name="TypeInfo">The state's source-generated System.Text.Json metadata.</param>
/// <param name="Serialize">Writes a state of <paramref name="StateType"/> as UTF-8 JSON, with the metadata.</param>
/// <param name="Deserialize">Reads UTF-8 JSON as a state of <paramref name="StateType"/>, with the same metadata.</param>
internal sealed record SnapshotRegistration(
    Type StateType,
    int StateVersion,
    int Every,
    JsonTypeInfo TypeInfo,
    Func<object, byte[]> Serialize,
    Func<ReadOnlyMemory<byte>, object?> Deserialize);
