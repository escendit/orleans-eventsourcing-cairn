// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// A seeded stream and a silo to activate its grain in, again and again: the shared setup of the activation
/// benchmarks.
/// </summary>
public sealed class ColdActivation : IAsyncDisposable
{
    /// <summary>
    /// The aggregate id of the seeded stream.
    /// </summary>
    public const string AggregateId = "ledger-0001";

    private readonly int _events;
    private BenchmarkJournal? _journal;
    private LedgerSilo? _silo;

    private ColdActivation(int events)
    {
        _events = events;
    }

    private LedgerSilo Silo => _silo ?? throw new InvalidOperationException("The silo isn't started.");

    /// <summary>
    /// Starts PostgreSQL and a silo, seeds a stream with events of a stored type, and checks that the grain activates
    /// on all of them.
    /// </summary>
    /// <param name="storedType">The stored type of every event.</param>
    /// <param name="events">The number of events.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The setup.</returns>
    public static Task<ColdActivation> StartAsync(
        string storedType,
        int events,
        CancellationToken cancellationToken) =>
        StartAsync(storedType, events, snapshotVersion: null, cancellationToken);

    /// <summary>
    /// Starts PostgreSQL and a silo, seeds a stream with events of a stored type, and checks that the grain activates
    /// on all of them. With a snapshot version, the aggregate takes snapshots (every 1,000 events, the default), and
    /// the stream has a snapshot at that version, so an activation reads it and the events after it.
    /// </summary>
    /// <param name="storedType">The stored type of every event.</param>
    /// <param name="events">The number of events.</param>
    /// <param name="snapshotVersion">
    /// The version of the stream's snapshot, from 1 to <paramref name="events"/>; or <see langword="null"/> for an
    /// aggregate that takes no snapshots.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The setup.</returns>
    public static async Task<ColdActivation> StartAsync(
        string storedType,
        int events,
        int? snapshotVersion,
        CancellationToken cancellationToken)
    {
        var activation = new ColdActivation(events);
        try
        {
            var journal = activation._journal = await BenchmarkJournal.StartAsync(cancellationToken);
            await JournalSeeder.SeedAsync(
                journal.Store,
                AggregateId,
                storedType,
                events,
                cancellationToken);
            if (snapshotVersion is { } version)
            {
                await JournalSeeder.SeedSnapshotAsync(journal.SnapshotStore, AggregateId, version, cancellationToken);
                activation._silo = await LedgerSilo.StartAsync(
                    journal,
                    aggregate => LedgerRegistration.ConfigureWithSnapshots(
                        aggregate,
                        JournalAggregateBuilder.DefaultSnapshotEvery),
                    null,
                    cancellationToken);
            }
            else
            {
                activation._silo = await LedgerSilo.StartAsync(journal, cancellationToken);
            }

            await activation.ActivateAsync(cancellationToken);
            return activation;
        }
        catch
        {
            await activation.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Deactivates the grain, and waits until it's gone.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the grain is deactivated.</returns>
    public Task DeactivateAsync(CancellationToken cancellationToken) =>
        Silo.DeactivateAsync(AggregateId, cancellationToken);

    /// <summary>
    /// Calls the grain: after <see cref="DeactivateAsync"/>, the call activates it, which reads, upcasts, and folds
    /// every event of its stream.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The grain's version.</returns>
    /// <exception cref="InvalidOperationException">The grain didn't read every seeded event.</exception>
    public async Task<int> ActivateAsync(CancellationToken cancellationToken)
    {
        var version = await Silo.Ledger(AggregateId).GetConfirmedVersion(cancellationToken);
        return version == _events
            ? version
            : throw new InvalidOperationException($"The grain activated at version {version}, not {_events}.");
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_silo is not null)
        {
            await _silo.DisposeAsync();
        }

        if (_journal is not null)
        {
            await _journal.DisposeAsync();
        }
    }
}
