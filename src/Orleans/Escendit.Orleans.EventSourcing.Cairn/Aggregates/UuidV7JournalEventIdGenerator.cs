// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

/// <summary>
/// Generates UUIDv7 event ids, whose timestamp is the time the event was raised, so ids sort by that time.
/// </summary>
internal sealed class UuidV7JournalEventIdGenerator : IJournalEventIdGenerator
{
    /// <inheritdoc />
    public Guid NewId(DateTimeOffset raisedAt) => Guid.CreateVersion7(raisedAt);
}
