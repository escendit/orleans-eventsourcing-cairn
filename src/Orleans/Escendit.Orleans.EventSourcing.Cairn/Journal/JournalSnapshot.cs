// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// An aggregate's confirmed state at a version, as JSON: a cache of what its events up to that version fold into.
/// </summary>
/// <param name="Version">The aggregate's version the state is at, from 1.</param>
/// <param name="StateVersion">The state's version, from the aggregate's registration, from 1.</param>
/// <param name="StateHash">The hash of the state's JSON contract, computed by Cairn.</param>
/// <param name="Data">The state's UTF-8 JSON, exactly as the serializer wrote it.</param>
public sealed record JournalSnapshot(int Version, int StateVersion, string StateHash, ReadOnlyMemory<byte> Data);
