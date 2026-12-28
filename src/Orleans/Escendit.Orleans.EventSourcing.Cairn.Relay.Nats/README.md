# Escendit.Orleans.EventSourcing.Cairn.Relay.Nats

The NATS JetStream publisher of `Escendit.Orleans.EventSourcing.Cairn.Relay`. It publishes each relayed event through
the `Escendit.Orleans.Streaming.Nats` stream provider, as the provider's CloudEvent, on the provider's stream, as
stored and never upcast.

```csharp
builder.Services.AddSingleton<INatsConnection>(_ => new NatsConnection(new NatsOpts { Url = natsUrl }));
builder.UseOrleansClient(client => client.AddNatsStreams("nats", options => options.TypePrefix = "com.example."));
builder.Services.AddCairnRelay("orders-to-nats", relay => relay
    .WithNatsStreamsPublisher("nats")
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()));
```

- The relay's host needs the NATS stream provider, by a cluster client or a silo, under the name. The type prefix is
  the provider's `NatsStreamOptions.TypePrefix`, and every event type the relay publishes must start with it.
- Each event goes to the stream of its event type and aggregate, such as
  `StreamId.Create("sales.order.placed.v1", "org-01/order-0001")`, as a `CloudEvent`: every stored attribute as
  written, the stored bytes as `data`, and the extensions `organization`, `aggregatetype`, `aggregateversion`,
  `partitionkey` (the provider's default when the row has none), `authtype`, `authid`, `raisedat`, and `recordedat`,
  with `dataref`, `correlationid`, `causationid`, `traceparent`, and `tracestate` when the row has them.
- JetStream drops an event published again within its `DuplicateWindow`, by its `id`. Consumers still de-duplicate on
  `id`, and order a stream's events by `aggregateversion`.
- An event the provider can never publish, such as one whose aggregate id holds a `.`, whose `type` isn't the prefix
  and `{domain}.{entity}.{event}.v{major}`, or which has no `dataschema`, throws
  `RelayedEventNotPublishableException` before anything of its batch is published, and its partition stops until it
  can be.

**In development for version 2.** The design is in
[ADR 0012](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0012-relay-the-journal-to-nats-jetstream.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md): see
[Relaying to NATS JetStream](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#relaying-to-nats-jetstream) and
[Running the relay](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#running-the-relay).
