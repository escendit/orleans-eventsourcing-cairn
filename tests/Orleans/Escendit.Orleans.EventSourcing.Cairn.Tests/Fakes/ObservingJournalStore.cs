// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

/// <summary>
/// A journal store in memory that records the span current on each call, as a database client's span would see its
/// parent, and that can fail its first reads with a <see cref="TimeoutException"/>.
/// </summary>
internal sealed class ObservingJournalStore : IJournalStore
{
    private readonly InMemoryJournalStore _store = new();
    private readonly ConcurrentQueue<Activity?> _spans = new();
    private int _failingReads;

    /// <summary>
    /// Initializes a new instance of the <see cref="ObservingJournalStore"/> class.
    /// </summary>
    /// <param name="failingReads">How many of its first reads fail.</param>
    public ObservingJournalStore(int failingReads = 0) => _failingReads = failingReads;

    /// <summary>
    /// Gets the spans current on each call, in order: <see langword="null"/> for a call outside a span.
    /// </summary>
    /// <value>The spans.</value>
    public IReadOnlyList<Activity?> Spans => [.. _spans];

    /// <inheritdoc />
    public Task<bool> AppendAsync(
        JournalStreamId stream,
        int expectedVersion,
        IReadOnlyList<JournalEvent> events,
        CancellationToken cancellationToken)
    {
        _spans.Enqueue(Activity.Current);
        return _store.AppendAsync(stream, expectedVersion, events, cancellationToken);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RecordedJournalEvent> ReadAsync(
        JournalStreamId stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _spans.Enqueue(Activity.Current);
        await Task.Yield();
        if (Interlocked.Decrement(ref _failingReads) >= 0)
        {
            throw new TimeoutException("The journal didn't answer in time.");
        }

        await foreach (var recorded in _store.ReadAsync(stream, cancellationToken))
        {
            yield return recorded;
        }
    }
}
