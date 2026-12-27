// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Aggregates;

/// <summary>
/// Runs a command on a journaled aggregate: decide on the current state, raise the events conditionally, and after a
/// lost conflict reload and decide again on the new state, up to a limit.
/// </summary>
internal static class ConditionalExecution
{
    /// <summary>
    /// Runs a command.
    /// </summary>
    /// <typeparam name="TState">The aggregate's state.</typeparam>
    /// <typeparam name="TEvent">The aggregate's event base type.</typeparam>
    /// <typeparam name="TEnvelope">An event in its envelope, with its metadata, as it's raised.</typeparam>
    /// <param name="getState">Gets the current state.</param>
    /// <param name="decide">The command's decision: pure, the events to raise, or an exception that rejects it.</param>
    /// <param name="record">Creates the metadata of the decided events, once per attempt.</param>
    /// <param name="raise">Raises the events conditionally; <see langword="false"/> when a conflict was lost.</param>
    /// <param name="refresh">Reloads the state.</param>
    /// <param name="maxAttempts">The most times the command is decided, from 1.</param>
    /// <returns>A task that completes when the events are raised, or when there are none.</returns>
    /// <exception cref="AggregateConflictException">Every attempt lost a conflict.</exception>
    /// <exception cref="InvalidOperationException">The decision returned <see langword="null"/>.</exception>
    public static async Task RunAsync<TState, TEvent, TEnvelope>(
        Func<TState> getState,
        Func<TState, TEvent[]> decide,
        Func<TEvent[], IReadOnlyList<TEnvelope>> record,
        Func<IReadOnlyList<TEnvelope>, Task<bool>> raise,
        Func<Task> refresh,
        int maxAttempts)
    {
        ArgumentNullException.ThrowIfNull(getState);
        ArgumentNullException.ThrowIfNull(decide);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(raise);
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            // An exception from the decision is the command's rejection, on the state it ran on: it passes through.
            var events = decide(getState())
                ?? throw new InvalidOperationException("The command returned null instead of the events to raise.");
            if (events.Length == 0)
            {
                return;
            }

            // The metadata is created once per attempt: a new attempt may decide on other events.
            if (await raise(record(events)))
            {
                return;
            }

            // Reload for the next attempt; after the last one there is none.
            if (attempt < maxAttempts)
            {
                await refresh();
            }
        }

        throw new AggregateConflictException(maxAttempts);
    }
}
