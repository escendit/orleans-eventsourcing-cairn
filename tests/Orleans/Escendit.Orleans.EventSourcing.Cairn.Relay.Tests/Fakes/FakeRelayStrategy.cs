// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Relay.Tests.Fakes;

using System.Collections.Concurrent;
using Escendit.Orleans.EventSourcing.Cairn.Relay.Strategies;

/// <summary>
/// A strategy with one partition, or the ones a test lists, whose claims and findings a test sets up in order, and
/// which logs what it's asked.
/// </summary>
/// <param name="log">The log.</param>
public sealed class FakeRelayStrategy(RelayLog log) : IJournalRelayStrategy
{
    /// <summary>
    /// The one partition, unless a test lists others.
    /// </summary>
    public static readonly RelayPartition Partition = new("sales.order");

    private readonly ConcurrentQueue<IRelayClaim?> _claims = new();
    private readonly ConcurrentQueue<IReadOnlyList<RelayValidationFinding>> _findings = new();
    private Exception? _validationFailure;

    /// <inheritdoc />
    public RelayOrdering Ordering { get; init; } = RelayOrdering.PerPartition;

    /// <summary>
    /// Gets the partitions, in the order the relay claims them: each claim set up goes to the next one claimed.
    /// </summary>
    /// <value>The partitions; <see cref="Partition"/> alone by default.</value>
    public IReadOnlyList<RelayPartition> Partitions { get; init; } = [Partition];

    /// <summary>
    /// Adds what the next claim of the partition returns: a claim, or <see langword="null"/> when another instance
    /// holds it. Once they're used up, the partition is held elsewhere.
    /// </summary>
    /// <param name="claim">The claim, or <see langword="null"/>.</param>
    /// <returns>The same strategy.</returns>
    public FakeRelayStrategy ThenClaim(IRelayClaim? claim)
    {
        _claims.Enqueue(claim);
        return this;
    }

    /// <summary>
    /// Adds what the next startup checks find. Once they're used up, they find nothing.
    /// </summary>
    /// <param name="findings">The findings.</param>
    /// <returns>The same strategy.</returns>
    public FakeRelayStrategy ThenFind(params RelayValidationFinding[] findings)
    {
        _findings.Enqueue(findings);
        return this;
    }

    /// <summary>
    /// Makes every run of the startup checks throw, as when the database can't be reached.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>The same strategy.</returns>
    public FakeRelayStrategy ThenThrowOnValidate(Exception exception)
    {
        _validationFailure = exception;
        return this;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RelayPartition>> GetPartitionsAsync(string relay, CancellationToken cancellationToken)
    {
        log.Add("partitions");
        return Task.FromResult(Partitions);
    }

    /// <inheritdoc />
    public Task<IRelayClaim?> TryClaimAsync(string relay, RelayPartition partition, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(partition);
        var claim = _claims.TryDequeue(out var next) ? next : null;
        log.Add(claim is null ? $"claim:{partition.Name}:held" : $"claim:{partition.Name}");
        return Task.FromResult(claim);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RelayValidationFinding>> ValidateAsync(string relay, CancellationToken cancellationToken)
    {
        log.Add("validate");
        if (_validationFailure is not null)
        {
            return Task.FromException<IReadOnlyList<RelayValidationFinding>>(_validationFailure);
        }

        return Task.FromResult(_findings.TryDequeue(out var findings) ? findings : []);
    }
}
