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
  `StreamId.Create(aggregateType, "<organization>/<aggregate id>")`, as streams of `RelayedEvent`: subscribe with
  `GetStream<RelayedEvent>`, since Orleans binds a stream to one item type in a process.
  `OrleansStreamPublisherOptions.StreamIdMapper` changes the stream, and `OrleansStreamJournalEventPublisher<TItem>`
  publishes another item type, on streams of that type, for a stream provider with its own conventions. Create it
  with `relay.WithPublisher(services => new OrleansStreamJournalEventPublisher<TItem>(services, options, mapItem))`.
  Its delivery is the stream provider's: memory streams lose what's in flight when a silo stops.
- `Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` publishes to NATS JetStream, through the
  `Escendit.Orleans.Streaming.Nats` stream provider: `relay.WithNatsStreamsPublisher("nats")`.
- Another broker is an `IJournalEventPublisher` of your own.
- The relay publishes nothing while its strategy's startup checks find an error. Each relay has a health check,
  `cairn-relay:<relay name>`, tagged `startup` and `ready`: unhealthy until the checks pass and once the relay has
  stopped, degraded with their warnings or a lag above `JournalRelayOptions.LagThreshold`. The lag is how long a
  partition has been behind, on every probe until it catches up: from the oldest event read and not yet published,
  or, between two batches while the strategy says more follow, from the newest one published. Add the health check
  service with `services.AddHealthChecks()`.
- Publishes are traced and measured under the names in `CairnRelayTelemetry`, the journal's: `cairn.relay.publish`,
  `cairn.relay.publishes`, `cairn.relay.retries`, `cairn.relay.batch.events`, and `cairn.relay.lag`, from each event's
  `recorded_at` to its publish, tagged with the relay's name and the aggregate type only.

**In development for version 2.** The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md): see [Running the relay](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#running-the-relay),
the [relay's options](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#journalrelayoptions), and its
[startup checks and health](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#the-relays-startup-checks-and-health).
