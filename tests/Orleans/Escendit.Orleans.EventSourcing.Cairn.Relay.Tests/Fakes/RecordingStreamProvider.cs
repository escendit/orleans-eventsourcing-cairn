// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using global::Orleans.Runtime;
using global::Orleans.Streams;

/// <summary>
/// A stream provider that records each item published, with its stream, and fails at a numbered item.
/// </summary>
/// <param name="name">The provider's name.</param>
public sealed class RecordingStreamProvider(string name) : IStreamProvider
{
    private readonly Lock _lock = new();
    private readonly List<(StreamId Stream, object Item)> _published = [];

    /// <summary>
    /// Gets or sets the number of the item, from 1, that fails to publish, or 0 for none.
    /// </summary>
    /// <value>The number.</value>
    public int FailAt { get; set; }

    /// <summary>
    /// Gets each item published, with its stream, in order.
    /// </summary>
    /// <value>The items.</value>
    public IReadOnlyList<(StreamId Stream, object Item)> Published
    {
        get
        {
            lock (_lock)
            {
                return [.. _published];
            }
        }
    }

    /// <inheritdoc />
    public string Name => name;

    /// <inheritdoc />
    public bool IsRewindable => false;

    /// <inheritdoc />
    public IAsyncStream<T> GetStream<T>(StreamId streamId) => new RecordingStream<T>(this, streamId);

    private Task Publish(StreamId stream, object? item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (_lock)
        {
            if (_published.Count + 1 == FailAt)
            {
                return Task.FromException(new InvalidOperationException("The stream provider is unavailable."));
            }

            _published.Add((stream, item));
        }

        return Task.CompletedTask;
    }

    private sealed class RecordingStream<T>(RecordingStreamProvider owner, StreamId streamId) : IAsyncStream<T>
    {
        public bool IsRewindable => false;

        public string ProviderName => owner.Name;

        public StreamId StreamId => streamId;

        public Task OnNextAsync(T item, StreamSequenceToken? token = null) => owner.Publish(streamId, item);

        public Task OnNextBatchAsync(IEnumerable<T> batch, StreamSequenceToken? token = null) =>
            throw new NotSupportedException();

        public Task OnCompletedAsync() => throw new NotSupportedException();

        public Task OnErrorAsync(Exception ex) => throw new NotSupportedException();

        // The publisher only publishes: subscribing isn't part of the fake.
        public Task<StreamSubscriptionHandle<T>> SubscribeAsync(IAsyncObserver<T> observer) =>
            throw new NotSupportedException();

        public Task<StreamSubscriptionHandle<T>> SubscribeAsync(
            IAsyncObserver<T> observer,
            StreamSequenceToken? token,
            string? filterData = null) =>
            throw new NotSupportedException();

        public Task<StreamSubscriptionHandle<T>> SubscribeAsync(IAsyncBatchObserver<T> observer) =>
            throw new NotSupportedException();

        public Task<StreamSubscriptionHandle<T>> SubscribeAsync(
            IAsyncBatchObserver<T> observer,
            StreamSequenceToken? token) =>
            throw new NotSupportedException();

        public Task<IList<StreamSubscriptionHandle<T>>> GetAllSubscriptionHandles() =>
            throw new NotSupportedException();

        public bool Equals(IAsyncStream<T>? other) => other is not null && other.StreamId.Equals(streamId);

        public int CompareTo(IAsyncStream<T>? other) => other is null ? 1 : streamId.CompareTo(other.StreamId);
    }
}
