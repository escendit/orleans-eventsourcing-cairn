// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Stamps;

/// <summary>
/// The registration of <c>sales.stamped_order</c>'s events.
/// </summary>
public static class StampedOrderRegistration
{
    /// <summary>
    /// The aggregate type.
    /// </summary>
    public const string AggregateType = "sales.stamped_order";

    /// <summary>
    /// The stored type of <see cref="StampedOrderPlaced"/>.
    /// </summary>
    public const string PlacedType = "com.example.sales.stamped_order.placed.v1";

    /// <summary>
    /// The stored type of <see cref="StampedOrderNoted"/>.
    /// </summary>
    public const string NotedType = "com.example.sales.stamped_order.noted.v1";

    /// <summary>
    /// The stored type of <see cref="StampedLineAdded"/>.
    /// </summary>
    public const string LineAddedType = "com.example.sales.stamped_order.line-added.v1";

    /// <summary>
    /// The stored type of <see cref="StampedLineRemoved"/>.
    /// </summary>
    public const string LineRemovedType = "com.example.sales.stamped_order.line-removed.v1";

    /// <summary>
    /// Registers every event.
    /// </summary>
    /// <param name="aggregate">The builder.</param>
    public static void Configure(JournalAggregateBuilder aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        aggregate
            .WithEvent(StampedOrderJson.Default.StampedOrderPlaced, PlacedType, Schema("placed"))
            .WithEvent(StampedOrderJson.Default.StampedOrderNoted, NotedType, Schema("noted"))
            .WithEvent(StampedOrderJson.Default.StampedLineAdded, LineAddedType, Schema("line-added"))
            .WithEvent(StampedOrderJson.Default.StampedLineRemoved, LineRemovedType, Schema("line-removed"));
    }

    /// <summary>
    /// Registers every event, as <see cref="Configure"/> does, with snapshots of the state.
    /// </summary>
    /// <param name="aggregate">The builder.</param>
    /// <param name="every">How many events past its last snapshot the grain takes another.</param>
    /// <param name="stateVersion">The state's version.</param>
    public static void ConfigureWithSnapshots(JournalAggregateBuilder aggregate, int every, int stateVersion = 1)
    {
        Configure(aggregate);
        aggregate.WithSnapshots(StampedOrderJson.Default.StampedOrderState, stateVersion, every);
    }

    private static string Schema(string name) =>
        $"https://example.com/schemas/sales/stamped_order/{name}/v1.0.json";
}
