// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Sales;

/// <summary>
/// How the <c>sales.order</c> test aggregate's events are stored: the one configuration every test reuses.
/// </summary>
public static class SalesOrderRegistration
{
    /// <summary>
    /// The aggregate type.
    /// </summary>
    public const string AggregateType = "sales.order";

    /// <summary>
    /// The stored type of <see cref="OrderPlaced"/>.
    /// </summary>
    public const string PlacedType = "com.example.sales.order.placed.v2";

    /// <summary>
    /// The dataschema of <see cref="OrderPlaced"/>: version 2.1.
    /// </summary>
    public const string PlacedSchema = "https://example.com/schemas/sales/order/placed/v2.1.json";

    /// <summary>
    /// The stored type of <see cref="OrderLineAdded"/>.
    /// </summary>
    public const string LineAddedType = "com.example.sales.order.line-added.v1";

    /// <summary>
    /// The dataschema of <see cref="OrderLineAdded"/>: version 1.0.
    /// </summary>
    public const string LineAddedSchema = "https://example.com/schemas/sales/order/line-added/v1.0.json";

    /// <summary>
    /// Registers the current shape of every event, and the upcaster from <c>placed.v1</c>.
    /// </summary>
    /// <param name="aggregate">The builder.</param>
    public static void Configure(JournalAggregateBuilder aggregate)
    {
        ArgumentNullException.ThrowIfNull(aggregate);
        aggregate
            .WithEvent(SalesOrderJson.Default.OrderPlaced, PlacedType, PlacedSchema)
            .WithEvent(SalesOrderJson.Default.OrderLineAdded, LineAddedType, LineAddedSchema)
            .WithUpcaster<OrderPlacedV1, OrderPlaced>(SalesOrderJson.Default.OrderPlacedV1, SalesOrderUpcasters.ToV2);
    }

    /// <summary>
    /// Registers the <c>sales.order</c> events and upcasters, as <see cref="Configure"/> does, with snapshots of the
    /// state.
    /// </summary>
    /// <param name="aggregate">The aggregate's builder.</param>
    /// <param name="every">How many events past its last snapshot the grain takes another.</param>
    /// <param name="stateVersion">The state's version.</param>
    public static void ConfigureWithSnapshots(JournalAggregateBuilder aggregate, int every, int stateVersion = 1)
    {
        Configure(aggregate);
        aggregate.WithSnapshots(SalesOrderJson.Default.SalesOrderState, stateVersion, every);
    }
}
