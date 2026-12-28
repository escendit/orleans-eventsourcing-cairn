// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests.Fakes;

using System.Collections.Concurrent;
using global::Orleans.Runtime;
using global::Orleans.Streams;

/// <summary>
/// A stream provider that binds each stream to the first item type it's requested with, as Orleans' stream directory
/// does in a process, and hands the rest to another provider.
/// </summary>
/// <param name="inner">The provider that publishes.</param>
public sealed class SingleTypeStreamProvider(IStreamProvider inner) : IStreamProvider
{
    private readonly ConcurrentDictionary<StreamId, Type> _types = new();

    /// <inheritdoc />
    public string Name => inner.Name;

    /// <inheritdoc />
    public bool IsRewindable => inner.IsRewindable;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The stream was requested with another item type before.</exception>
    public IAsyncStream<T> GetStream<T>(StreamId streamId)
    {
        var type = _types.GetOrAdd(streamId, typeof(T));
        return type == typeof(T)
            ? inner.GetStream<T>(streamId)
            : throw new InvalidOperationException(
                $"Stream type mismatch: the stream was requested as {type.Name}, and now as {typeof(T).Name}.");
    }
}
