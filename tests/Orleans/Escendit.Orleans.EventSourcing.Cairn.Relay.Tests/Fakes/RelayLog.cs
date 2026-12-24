// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

/// <summary>
/// The order in which the fakes saw the relay act, shared by them, so a test can wait for an entry and check that a
/// batch was published before it was acknowledged.
/// </summary>
public sealed class RelayLog
{
    private readonly Lock _lock = new();
    private readonly List<string> _entries = [];
    private readonly List<(Func<IReadOnlyList<string>, bool> Condition, TaskCompletionSource Done)> _waiters = [];

    /// <summary>
    /// Gets the entries so far.
    /// </summary>
    /// <value>The entries, in order.</value>
    public IReadOnlyList<string> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries];
            }
        }
    }

    /// <summary>
    /// Adds an entry.
    /// </summary>
    /// <param name="entry">The entry, such as <c>publish:sales.order:1,2</c>.</param>
    public void Add(string entry)
    {
        List<TaskCompletionSource> done;
        lock (_lock)
        {
            _entries.Add(entry);
            var met = _waiters.Where(waiter => waiter.Condition(_entries)).ToList();
            foreach (var waiter in met)
            {
                _waiters.Remove(waiter);
            }

            done = [.. met.Select(waiter => waiter.Done)];
        }

        foreach (var waiter in done)
        {
            waiter.TrySetResult();
        }
    }

    /// <summary>
    /// Waits until an entry is in the log.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once the entry is there.</returns>
    public Task WaitForAsync(string entry, CancellationToken cancellationToken) =>
        WaitUntilAsync(entries => entries.Contains(entry), cancellationToken);

    /// <summary>
    /// Waits until an entry is in the log a number of times.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="count">How many times.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes once the entry is there that many times.</returns>
    public Task WaitForAsync(string entry, int count, CancellationToken cancellationToken) =>
        WaitUntilAsync(entries => entries.Count(found => found == entry) >= count, cancellationToken);

    private Task WaitUntilAsync(Func<IReadOnlyList<string>, bool> condition, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (condition(_entries))
            {
                return Task.CompletedTask;
            }

            _waiters.Add((condition, done));
        }

        return done.Task.WaitAsync(cancellationToken);
    }
}
