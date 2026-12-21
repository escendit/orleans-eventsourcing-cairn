# Escendit.Orleans.EventSourcing.Cairn

An event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider. Events are
stored as CloudEvents, and upcasters bring old event versions up to date when they're read.

This package holds the grain base class, the upcaster pipeline, and the Orleans wiring. The journal store is in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`, and its migrations in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

Each grain registers how its events are stored, and the upcasters that bring older majors up to date:

```csharp
silo.Services.AddJournalAggregate<OrderGrain>(a => a
    .Event(OrderJson.Default.OrderPlaced,
           type: "com.example.sales.order.placed.v2",
           dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .Upcast<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

The grain names its aggregate type with `[Aggregate("sales.order")]`. The registrations are checked when the silo
starts, and a problem stops it.

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
