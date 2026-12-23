// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Benchmarks.Ledger;

/// <summary>
/// How the <c>bench.ledger</c> aggregate's events are stored: <c>posted</c> with no upcaster, <c>noted</c> with a
/// chain of one step, and <c>moved</c> with a chain of three.
/// </summary>
public static class LedgerRegistration
{
    /// <summary>
    /// The aggregate type.
    /// </summary>
    public const string AggregateType = "bench.ledger";

    /// <summary>
    /// The stored type of <see cref="Posted"/>.
    /// </summary>
    public const string PostedType = "com.example.bench.ledger.posted.v1";

    /// <summary>
    /// The stored type of <see cref="NotedV1"/>.
    /// </summary>
    public const string NotedV1Type = "com.example.bench.ledger.noted.v1";

    /// <summary>
    /// The stored type of <see cref="MovedV1"/>.
    /// </summary>
    public const string MovedV1Type = "com.example.bench.ledger.moved.v1";

    /// <summary>
    /// The memo of every benchmark event, so each stored event is about the size of a small domain event.
    /// </summary>
    public const string Memo = "Monthly service fee, account 0001, period 2026-12";

    private const string NotedType = "com.example.bench.ledger.noted.v2";
    private const string MovedType = "com.example.bench.ledger.moved.v4";
    private const string Schemas = "https://example.com/schemas/bench/ledger/";

    /// <summary>
    /// Registers the current shape of every event, and the upcasters from the older majors.
    /// </summary>
    /// <param name="aggregate">The builder.</param>
    public static void Configure(JournalAggregateBuilder aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        aggregate
            .WithEvent(LedgerJson.Default.Posted, PostedType, Schemas + "posted/v1.0.json")
            .WithEvent(LedgerJson.Default.Noted, NotedType, Schemas + "noted/v2.0.json")
            .WithEvent(LedgerJson.Default.Moved, MovedType, Schemas + "moved/v4.0.json")
            .WithUpcaster<NotedV1, Noted>(LedgerJson.Default.NotedV1, LedgerUpcasters.ToV2)
            .WithUpcaster<MovedV1, MovedV2>(LedgerJson.Default.MovedV1, LedgerUpcasters.ToV2)
            .WithUpcaster<MovedV2, MovedV3>(LedgerJson.Default.MovedV2, LedgerUpcasters.ToV3)
            .WithUpcaster<MovedV3, Moved>(LedgerJson.Default.MovedV3, LedgerUpcasters.ToV4);
    }

    /// <summary>
    /// Registers the aggregate's events and upcasters, as <see cref="Configure"/> does, and takes snapshots of its
    /// state at state version 1.
    /// </summary>
    /// <param name="aggregate">The aggregate's registration.</param>
    /// <param name="every">How many events past its last snapshot an activation takes the next one.</param>
    public static void ConfigureWithSnapshots(JournalAggregateBuilder aggregate, int every)
    {
        Configure(aggregate);
        aggregate.WithSnapshots(LedgerJson.Default.LedgerState, stateVersion: 1, every);
    }
}
