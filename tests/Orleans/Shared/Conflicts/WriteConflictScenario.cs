// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Conflicts;

using global::Orleans;

/// <summary>
/// The write conflict from issue #8: an account at version 5 with balance 100, and two writers that both loaded
/// version 5. Writer A withdraws 80, then writer B withdraws 50.
/// </summary>
public static class WriteConflictScenario
{
    /// <summary>
    /// The version the account is at when both writers load it.
    /// </summary>
    public const int SeededVersion = 5;

    /// <summary>
    /// The balance the account has when both writers load it.
    /// </summary>
    public const int SeededBalance = 100;

    /// <summary>
    /// The amount writer A withdraws.
    /// </summary>
    public const int WriterAAmount = 80;

    /// <summary>
    /// The amount writer B withdraws.
    /// </summary>
    public const int WriterBAmount = 50;

    /// <summary>
    /// The ID of writer A's event.
    /// </summary>
    public const string WriterAEventId = "a-1";

    /// <summary>
    /// The ID of writer B's event.
    /// </summary>
    public const string WriterBEventId = "b-1";

    /// <summary>
    /// Seeds the stream, loads both writers, and runs both withdrawals one after the other.
    /// </summary>
    /// <param name="grains">The grain factory.</param>
    /// <param name="log">The event log the silo's grains use.</param>
    /// <param name="aggregateId">The stream, unique to the test.</param>
    /// <param name="mode">How both writers raise their events.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    public static async Task<WriteConflictOutcome> RunAsync(
        IGrainFactory grains,
        IConflictProbeLog log,
        string aggregateId,
        RaiseMode mode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grains);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentException.ThrowIfNullOrEmpty(aggregateId);

        ConflictProbeEvent[] seed =
        [
            .. Enumerable.Range(1, SeededVersion)
                .Select(n => new Deposited(SeededBalance / SeededVersion, $"seed-{n}")),
        ];
        if (!await log.AppendAsync(aggregateId, 0, seed, cancellationToken))
        {
            throw new InvalidOperationException($"The stream '{aggregateId}' isn't empty; use a fresh aggregate id.");
        }

        var writerA = grains.GetGrain<IConflictProbeGrain>($"{aggregateId}/a");
        var writerB = grains.GetGrain<IConflictProbeGrain>($"{aggregateId}/b");

        var loadedA = await writerA.Load(cancellationToken);
        var loadedB = await writerB.Load(cancellationToken);

        var resultA = await writerA.Withdraw(WriterAAmount, WriterAEventId, mode, cancellationToken);
        var resultB = await writerB.Withdraw(WriterBAmount, WriterBEventId, mode, cancellationToken);

        var reportA = await writerA.GetReport(cancellationToken);
        var reportB = await writerB.GetReport(cancellationToken);
        var stored = await log.ReadAsync(aggregateId, cancellationToken);

        return new WriteConflictOutcome(
            new WriterOutcome(loadedA, resultA, reportA),
            new WriterOutcome(loadedB, resultB, reportB),
            stored);
    }
}
