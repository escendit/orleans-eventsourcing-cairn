# Escendit.Orleans.EventSourcing.Cairn.Relay

The relay of `Escendit.Orleans.EventSourcing.Cairn`: it reads the stored events of the journal, in order, and
publishes them to a broker, at least once. It knows no database: a provider package, such as
`Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL`, brings the strategy that reads the journal.

```csharp
services.AddCairnRelay("orders-to-streams", relay => relay
    .WithPublisher<OrleansStreamJournalEventPublisher>()
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()));
services.Configure<OrleansStreamPublisherOptions>(options => options.StreamProviderName = "orders");
```

- The relay is a `BackgroundService` on any generic host. Each relay has a name, its own progress, exactly one
  publisher, and one provider and strategy.
- It publishes each batch, and acknowledges it only after the publish succeeds. A publish that fails is retried, the
  whole batch, with exponential backoff up to a cap (`JournalRelayOptions`). There's no dead-letter queue: an event
  that can never be published stops its partition.
- Events are published as stored, never upcast, as `RelayedEvent`: a CloudEvent with `specversion` `1.0`, `subject` the
  aggregate id, and the extensions `organization`, `aggregatetype`, and `aggregateversion`. Consumers deduplicate on
  `Id`, and order a stream's events by `AggregateVersion`.
- `OrleansStreamJournalEventPublisher` publishes each aggregate's events to one Orleans stream,
  `StreamId.Create(aggregateType, "<organization>/<aggregate id>")`. `OrleansStreamPublisherOptions.StreamIdMapper` and
  `ItemMapper` change the stream and the item for a stream provider with its own conventions. Its delivery is the stream
  provider's: memory streams lose what's in flight when a silo stops.
- Another broker is an `IJournalEventPublisher` of your own.

**In development for version 2.** The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md).
