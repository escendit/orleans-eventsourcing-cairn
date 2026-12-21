// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// One call Orleans made to <c>ApplyUpdatesToStorage</c> on a conflict probe grain.
/// </summary>
/// <param name="ExpectedVersion">The version Orleans expected the stream to be at.</param>
/// <param name="EventIds">The IDs of the events Orleans asked to append.</param>
/// <param name="Result">What the call returned.</param>
[GenerateSerializer]
[Alias("cairn.testing.conflicts.storage-call")]
public sealed record StorageCall(
    [property: Id(0)] int ExpectedVersion,
    [property: Id(1)] IReadOnlyList<string> EventIds,
    [property: Id(2)] bool Result);
