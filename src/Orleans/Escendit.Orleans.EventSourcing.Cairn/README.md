# Escendit.Orleans.EventSourcing.Cairn

An event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider. Events are
stored as CloudEvents, and upcasters bring old event versions up to date when they're read.

This package holds the grain base class, the upcaster pipeline, and the Orleans wiring. The journal store is in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`, and its migrations in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

Each grain registers how its events are stored, and the upcasters that bring older majors up to date. Every event
implements `IJournalEvent`: the current ones through the grain's event base type, and older majors on their own,
since they're only read and upcast, never raised.

```csharp
public abstract record OrderEvent : IJournalEvent;
public sealed record OrderPlaced(decimal Amount, string Currency) : OrderEvent;
public sealed record OrderPlacedV1(decimal Amount) : IJournalEvent;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectRequiredConstructorParameters = true,
    RespectNullableAnnotations = true)]
[JsonSerializable(typeof(OrderPlaced))]
[JsonSerializable(typeof(OrderPlacedV1))]
public sealed partial class OrderJson : JsonSerializerContext;

[Aggregate("sales.order")]
public sealed class OrderGrain : JournaledGrain<OrderState, OrderEvent> { /* … */ }

silo.Services.AddJournalAggregate<OrderGrain>(a => a
    .Event(OrderJson.Default.OrderPlaced,
           type: "com.example.sales.order.placed.v2",
           dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .Upcast<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

Each major is a standalone type; only the upcasters chain them, one major per step. The registrations are checked
when the silo starts, and a problem stops it.

Turn on `RespectRequiredConstructorParameters` and `RespectNullableAnnotations` in the events' JSON context. Without
them, a stored event that misses a required value reads with defaults, such as a `null` currency, instead of failing.
A property added in a minor version needs a default, such as `string? Reference = null`, so older minors still read.

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
