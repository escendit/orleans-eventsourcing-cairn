// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Infrastructure;

using System.Text.Json;
using Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;
using Escendit.Orleans.EventSourcing.Cairn.Journal;
using Escendit.Orleans.EventSourcing.Cairn.Snapshots;

/// <summary>
/// Builds stored <c>bench.ledger</c> events as the grain, or older code, wrote them, and seeds streams with them
/// through the journal store.
/// </summary>
public static class JournalSeeder
{
    private const int BatchSize = 1_000;

    /// <summary>
    /// Names a stream of <c>bench.ledger</c> in <see cref="LedgerSilo.Organization"/>.
    /// </summary>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <returns>The stream.</returns>
    public static JournalStreamId Stream(string aggregateId) =>
        new(LedgerRegistration.AggregateType, LedgerSilo.Organization, aggregateId);

    /// <summary>
    /// Gets the stored <c>data</c> of an event of a stored type: the same amount and memo in each, so events of every
    /// type are the same size.
    /// </summary>
    /// <param name="storedType">
    /// <see cref="LedgerRegistration.PostedType"/>, <see cref="LedgerRegistration.NotedV1Type"/>, or
    /// <see cref="LedgerRegistration.MovedV1Type"/>.
    /// </param>
    /// <returns>The data.</returns>
    public static byte[] Data(string storedType) => storedType switch
    {
        LedgerRegistration.PostedType => JsonSerializer.SerializeToUtf8Bytes(
            new Posted(1, LedgerRegistration.Memo), LedgerJson.Default.Posted),
        LedgerRegistration.NotedV1Type => JsonSerializer.SerializeToUtf8Bytes(
            new NotedV1(1, LedgerRegistration.Memo), LedgerJson.Default.NotedV1),
        LedgerRegistration.MovedV1Type => JsonSerializer.SerializeToUtf8Bytes(
            new MovedV1(1, LedgerRegistration.Memo), LedgerJson.Default.MovedV1),
        _ => throw new ArgumentOutOfRangeException(nameof(storedType), storedType, "Not a seeded event type."),
    };

    /// <summary>
    /// Creates events of a stored type, each with a new UUIDv7 id, and the attributes the grain stores.
    /// </summary>
    /// <param name="storedType">The stored type (see <see cref="Data"/>).</param>
    /// <param name="count">The number of events.</param>
    /// <returns>The events.</returns>
    public static JournalEvent[] CreateEvents(string storedType, int count)
    {
        var data = Data(storedType);
        var now = DateTimeOffset.UtcNow;
        var at = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
        var events = new JournalEvent[count];
        for (var i = 0; i < count; i++)
        {
            events[i] = new JournalEvent
            {
                Id = Guid.CreateVersion7(at),
                Source = LedgerSilo.Source,
                Type = storedType,
                DataContentType = "application/json",
                Data = data,
                AuthType = "app_user",
                AuthId = "user-01",
                OccurredAt = at,
                RaisedAt = at,
            };
        }

        return events;
    }

    /// <summary>
    /// Appends events of a stored type to a new stream, in batches.
    /// </summary>
    /// <param name="store">The journal store.</param>
    /// <param name="aggregateId">The aggregate id of the new stream.</param>
    /// <param name="storedType">The stored type (see <see cref="Data"/>).</param>
    /// <param name="count">The number of events.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream holds the events.</returns>
    public static async Task SeedAsync(
        IJournalStore store,
        string aggregateId,
        string storedType,
        int count,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var stream = Stream(aggregateId);
        for (var version = 0; version < count; version += BatchSize)
        {
            var events = CreateEvents(storedType, Math.Min(BatchSize, count - version));
            if (!await store.AppendAsync(stream, version, events, cancellationToken))
            {
                throw new InvalidOperationException($"The stream '{aggregateId}' was written while it was seeded.");
            }
        }
    }

    /// <summary>
    /// Writes the snapshot of a seeded stream at a version, as the silo would: the state every <c>posted.v1</c> event
    /// up to it folds into, with state version 1 and the build's state hash.
    /// </summary>
    /// <param name="store">The snapshot store.</param>
    /// <param name="aggregateId">The aggregate id.</param>
    /// <param name="version">The version, at which an event must be stored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the snapshot is written.</returns>
    public static Task SeedSnapshotAsync(
        IJournalSnapshotStore store,
        string aggregateId,
        int version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var state = new LedgerState { Count = version, Total = version };
        return store.WriteSnapshotAsync(Stream(aggregateId), Snapshot(version, state), cancellationToken);
    }

    /// <summary>
    /// Creates a snapshot of the ledger's state, with state version 1 and the build's state hash.
    /// </summary>
    /// <param name="version">The version the state is at.</param>
    /// <param name="state">The state.</param>
    /// <returns>The snapshot.</returns>
    public static JournalSnapshot Snapshot(int version, LedgerState state) =>
        new(
            version,
            1,
            StateContractHash.Compute(LedgerJson.Default.LedgerState),
            JsonSerializer.SerializeToUtf8Bytes(state, LedgerJson.Default.LedgerState));
}
