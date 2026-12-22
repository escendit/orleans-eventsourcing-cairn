// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

/// <summary>
/// A journal store in memory with a rival writer: while it has rival appends left, each append is beaten to its
/// version by a copy of its first event, under another id, so it loses the conflict.
/// </summary>
internal sealed class RivalJournalStore : IJournalStore
{
    private readonly InMemoryJournalStore _store = new();
    private int _rivalIds = 1_000;

    /// <summary>
    /// Gets or sets how many appends the rival writer still beats.
    /// </summary>
    /// <value>The number of appends.</value>
    public int RivalAppends { get; set; }

    /// <inheritdoc />
    public Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (RivalAppends > 0 && _store[stream].Count == expectedVersion)
        {
            RivalAppends--;
            var rival = events[0] with { Id = SequentialJournalEventIdGenerator.Id(++_rivalIds) };
            _store.Seed(stream, new RecordedJournalEvent(expectedVersion + 1, rival, InMemoryJournalStore.RecordedAt));
        }

        return _store.AppendAsync(stream, expectedVersion, events, cancellationToken);
    }

    /// <inheritdoc />
    public IAsyncEnumerable<RecordedJournalEvent> ReadAsync(JournalStreamId stream, CancellationToken cancellationToken) =>
        _store.ReadAsync(stream, cancellationToken);
}
