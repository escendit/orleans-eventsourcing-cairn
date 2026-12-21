// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn;

/// <summary>
/// Generates the CloudEvent <c>id</c> of each event a journal aggregate raises, once, when it's raised.
/// </summary>
/// <remarks>
/// <c>AddEventJournal</c> registers a generator of UUIDv7s unless one is registered already. A replacement must return
/// ids that are unique across the journal, and never <see cref="Guid.Empty"/>.
/// </remarks>
public interface IJournalEventIdGenerator
{
    /// <summary>
    /// Generates the id of an event.
    /// </summary>
    /// <param name="raisedAt">The time the event was raised, from the silo's <see cref="TimeProvider"/>.</param>
    /// <returns>The id.</returns>
    Guid NewId(DateTimeOffset raisedAt);
}
