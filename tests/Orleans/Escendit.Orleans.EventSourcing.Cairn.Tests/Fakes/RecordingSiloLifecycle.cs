// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Tests.Fakes;

using global::Orleans;
using global::Orleans.Runtime;

/// <summary>
/// A silo lifecycle that only records who subscribes, at which stage, so a test can run an observer itself.
/// </summary>
internal sealed class RecordingSiloLifecycle : ISiloLifecycle
{
    private readonly List<(string Name, int Stage, ILifecycleObserver Observer)> _subscriptions = [];

    /// <summary>
    /// Gets the subscriptions, in the order they were made.
    /// </summary>
    /// <value>The observer name, stage, and observer of each.</value>
    public IReadOnlyList<(string Name, int Stage, ILifecycleObserver Observer)> Subscriptions => _subscriptions;

    /// <inheritdoc />
    public int HighestCompletedStage => ServiceLifecycleStage.First;

    /// <inheritdoc />
    public int LowestStoppedStage => ServiceLifecycleStage.Last;

    /// <inheritdoc />
    public IDisposable Subscribe(string observerName, int stage, ILifecycleObserver observer)
    {
        _subscriptions.Add((observerName, stage, observer));
        return new Subscription();
    }

    private sealed class Subscription : IDisposable
    {
        public void Dispose()
        {
        }
    }
}
