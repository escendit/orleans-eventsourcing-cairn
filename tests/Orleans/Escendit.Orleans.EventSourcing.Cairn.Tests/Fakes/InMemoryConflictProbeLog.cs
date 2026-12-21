// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

/// <summary>
/// An in-memory <see cref="IConflictProbeLog"/>: an append succeeds only if the stream's event count is the expected
/// version.
/// </summary>
public sealed class InMemoryConflictProbeLog : IConflictProbeLog
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<ConflictProbeEvent>> _streams = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConflictProbeEvent>> ReadAsync(string stream, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            IReadOnlyList<ConflictProbeEvent> events = _streams.TryGetValue(stream, out var stored) ? [.. stored] : [];
            return Task.FromResult(events);
        }
    }

    /// <inheritdoc />
    public Task<bool> AppendAsync(
        string stream,
        int expectedVersion,
        IReadOnlyList<ConflictProbeEvent> events,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);
        lock (_lock)
        {
            if (!_streams.TryGetValue(stream, out var stored))
            {
                stored = [];
                _streams.Add(stream, stored);
            }

            if (stored.Count != expectedVersion)
            {
                return Task.FromResult(false);
            }

            stored.AddRange(events);
            return Task.FromResult(true);
        }
    }
}
