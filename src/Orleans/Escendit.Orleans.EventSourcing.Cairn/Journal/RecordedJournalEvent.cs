// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Journal;

/// <summary>
/// An event read back from the journal, with what the journal added when it was appended.
/// </summary>
/// <param name="Version">The aggregate's version after this event, from 1.</param>
/// <param name="Event">The event, exactly as it was appended.</param>
/// <param name="RecordedAt">The time the database recorded the event, in UTC.</param>
public sealed record RecordedJournalEvent(int Version, JournalEvent Event, DateTimeOffset RecordedAt);
