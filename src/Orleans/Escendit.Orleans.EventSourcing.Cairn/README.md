# Escendit.Orleans.EventSourcing.Cairn

An event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider. Events are
stored as CloudEvents, and upcasters bring old event versions up to date when they're read.

This package holds the grain base class, the upcaster pipeline, and the Orleans wiring. The journal store is in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`, and its migrations in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

A grain derives from `JournaledAggregate<TState, TEvent>`, runs its commands with `Execute`, and folds its events with
`Apply`. Each grain registers how its events are stored, and the upcasters that bring older majors up to date:

```csharp
[Aggregate("sales.order")]
[LogConsistencyProvider(ProviderName = "Journal")]
public sealed class OrderGrain : JournaledAggregate<OrderState, OrderEvent>, IOrderGrain
{
    public Task Place(decimal amount, string currency) =>
        Execute(state => state.Placed
            ? throw new InvalidOperationException("The order is placed already.")
            : [new OrderPlaced(amount, currency)]);

    protected override void Apply(OrderState state, OrderEvent domainEvent) { /* pure */ }
}

silo.AddCustomStorageBasedLogConsistencyProvider("Journal");
silo.AddEventJournal(options => options.Source = "/sales/order-service");
silo.Services.AddCairnPostgreSqlJournal();
silo.Services.AddJournalAggregate<OrderGrain>(aggregate => aggregate
    .WithEvent(OrderJson.Default.OrderPlaced,
               type: "com.example.sales.order.placed.v2",
               dataschema: "https://example.com/schemas/sales/order/placed/v2.1.json")
    .WithUpcaster<OrderPlacedV1, OrderPlaced>(OrderJson.Default.OrderPlacedV1, v1 => new OrderPlaced(v1.Amount, "EUR")));
```

Callers set the actor before calling, with `JournalRequestContext.SetActor("app_user", "user-0001")`, and grain keys
are `<organization>/<aggregate-id>`, such as `org-01/order-0001`.

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md):

- [Quick start](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#quick-start): events,
  the grain, migrations, and silo registration.
- [For grain authors](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#for-grain-authors):
  why commands raise conditionally, `LogStorage` and `CustomStorage`, moving from a plain `JournaledGrain`, event
  versions and upcasters, and
  [JSON for stored events](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#json-for-stored-events).
- [Configuration](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#configuration),
  [startup checks and health](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#startup-checks-and-health),
  and [telemetry](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#telemetry).
- [Limits](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#limits) and
  [versioning](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#versioning).
