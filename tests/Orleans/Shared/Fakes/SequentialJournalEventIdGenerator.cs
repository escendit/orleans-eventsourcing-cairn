// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Fakes;

using System.Collections.Concurrent;
using System.Globalization;

/// <summary>
/// An event id generator that returns <see cref="Id"/>(1), <see cref="Id"/>(2), and so on, and records the time it
/// was given for each, so tests never depend on random ids.
/// </summary>
public sealed class SequentialJournalEventIdGenerator : IJournalEventIdGenerator
{
    private readonly ConcurrentQueue<DateTimeOffset> _raisedAt = new();
    private int _issued;

    /// <summary>
    /// Gets the time each id was generated for, in order.
    /// </summary>
    /// <value>The times.</value>
    public IReadOnlyCollection<DateTimeOffset> RaisedAt => _raisedAt;

    /// <summary>
    /// Gets the id generated in the given place: a fixed UUIDv7 that ends in the number.
    /// </summary>
    /// <param name="number">The place, from 1.</param>
    /// <returns>The id.</returns>
    public static Guid Id(int number) =>
        Guid.Parse($"01940000-0000-7000-8000-{number.ToString("D12", CultureInfo.InvariantCulture)}", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public Guid NewId(DateTimeOffset raisedAt)
    {
        _raisedAt.Enqueue(raisedAt);
        return Id(Interlocked.Increment(ref _issued));
    }
}
