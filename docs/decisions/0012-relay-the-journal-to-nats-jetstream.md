# 0012. Relay the journal to NATS JetStream through its Orleans stream provider

- Status: Proposed
- Date: 2026-12-28
- Issue: #68

## Context

[ADR 0007](0007-relay-the-journal-through-a-strategy.md) ships one publisher, `OrleansStreamJournalEventPublisher`,
and rejected a broker client in Cairn: each brings a dependency and its versions to every user, while Orleans Streams
lets the stream provider choose the broker. It publishes each `RelayedEvent` itself, on
`StreamId.Create(aggregateType, "<organization>/<aggregate id>")`.

`Escendit.Orleans.Streaming.Nats`, an Orleans stream provider for NATS JetStream on the same Orleans version line,
rejects both:

- its queue adapter accepts only a CloudEvents SDK `CloudEvent`;
- its `DefaultCloudEventStreamIdMapper` wants one stream per **event type**: the namespace is the `type` without
  `TypePrefix` (`sales.order.placed.v1`), and the key is `{organization}/{aggregate-id}`.

#52 gave the Orleans Streams publisher two seams, the stream id (`RelayedEvent → StreamId`) and the stream item
(`RelayedEvent → object`), with ADR 0007's mapping as the default. It published every item on a stream of `object`.

What the provider (10.4.2) does with an event, before it publishes any event of the batch:

- it checks the envelope: `id`, `source`, `type`, `time`, `datacontenttype`, `dataschema`, `subject`, and the
  extensions `organization` and `partitionkey` are required, and a `traceparent` that's set must be W3C's;
- it checks that the event's organization is the stream key's, and that its mapper maps the event to the stream it's
  published on;
- it builds the subject `{SubjectPrefix}.{partition}.{organization}.{domain}.{entity}.{event}.v{major}.{aggregate-id}`,
  where the partition is `FNV-1a-32(partitionkey) mod PartitionCount`. The `type` must be `TypePrefix` followed by
  exactly `{domain}.{entity}.{event}.v{major}`, and each value must be one subject token: not empty, with no `.`, `*`,
  `>`, white space, or invisible format character. The organization and the event type can't hold a `/`;
- it publishes in binary mode, with `Nats-Msg-Id` set to the `id`, so JetStream drops a duplicate within the stream's
  `DuplicateWindow` (2 minutes by default), and it has the event once `OnNextAsync` completes.

Its envelope validator and subject rules are internal; its mapper and its options are public, and its options are
named after the provider.

A stored row has almost every attribute the provider requires. Two can be missing: `partitionkey` is optional in
Cairn, and so is `dataschema` (its column is nullable). An aggregate id, an organization, or a type can break the
subject rules. Under ADR 0007 a batch that can never be published stops its partition: it's retried and never
skipped.

## Decision

### A sixth package

`Escendit.Orleans.EventSourcing.Cairn.Relay.Nats` holds the NATS publisher. It depends on `Cairn.Relay`,
`Escendit.Orleans.Streaming.Nats`, and `CloudNative.CloudEvents`, and not on the core `Cairn` package: the relay never
upcasts. It's versioned after the Orleans version like every Cairn package, and so is the provider, which it
references at `$(OrleansVersion)`.

This amends ADR 0007's rejection of a broker client, for this one provider: an application that doesn't use NATS never
references the package, so no one else gets its dependencies.

### Through Orleans Streams

```csharp
services.AddCairnRelay("orders-to-nats", relay => relay
    .WithNatsStreamsPublisher("nats")
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon()));
```

`WithNatsStreamsPublisher(streamProviderName)` publishes through the NATS stream provider registered under that name
in the relay's host, by a cluster client or a silo (`AddNatsStreams`). Like the Orleans Streams publisher, it publishes
a batch's events one at a time, in order, and stops at the first that fails. `Cairn.Relay`'s API doesn't change.

It publishes on streams of `CloudEvent` (`GetStream<CloudEvent>`). Orleans binds a stream to one item type in a
process: a relay in a silo whose grains use the stream, or in a client that subscribes to it, as `CloudEvent`, as the
provider's consumers do, would fail every publish on a stream of `object` with a type mismatch, and stop the partition.

So the Orleans Streams publisher's item seam is typed. `OrleansStreamJournalEventPublisher<TItem>` takes a
`RelayedEvent → TItem` mapping, and publishes on streams of `TItem`. `OrleansStreamJournalEventPublisher` publishes
the `RelayedEvent` itself, on streams of `RelayedEvent`, and its options keep the stream id seam only. The NATS
publisher checks the batch, then publishes through `OrleansStreamJournalEventPublisher<CloudEvent>`, with the
provider's stream and its CloudEvent as the two mappings.

The relay reads the provider's `TypePrefix` from the provider's own options, named after it, so the two can't
disagree, and an application sets it once.

### The CloudEvent

Built from the `RelayedEvent`, **as stored, and never upcast**:

| CloudEvent | From |
| --- | --- |
| `id`, `source`, `type`, `time`, `datacontenttype`, `dataschema`, `subject` | As stored; `subject` is the aggregate id, `time` is `occurred_at`. |
| `data` | The stored bytes, byte for byte. |
| `organization`, `aggregatetype`, `aggregateversion` (an integer) | As ADR 0007's wire format. |
| `partitionkey` | As stored; when the row has none, the provider's default, `{organization}/{domain}/{entity}/{aggregate-id}`, with the domain and the entity from the `type`. |
| `dataref`, `correlationid`, `causationid`, `traceparent`, `tracestate`, `authtype`, `authid` | As stored, left out when the row has none. |
| `raisedat`, `recordedat` (Timestamps) | `raised_at` and `recorded_at`: every stored attribute is published, and `time` carries only `occurred_at`. |

The stream is the one the provider's own public `DefaultCloudEventStreamIdMapper` gives the CloudEvent, with the
provider's `TypePrefix`: one stream per event type and aggregate.

The provider writes every attribute as a `ce-*` header. It decodes an extension it doesn't know, such as
`aggregateversion`, `raisedat`, or `recordedat`, as a string, so an Orleans consumer parses those itself.

### Checked before it's published

The publisher checks every event of a batch before it publishes any, against the provider's documented rules: the
`type`'s prefix and shape, each subject token, a `/` in the organization, the required attributes (`dataschema`
among them), and the form of a `traceparent`. An event that fails throws `RelayedEventNotPublishableException`,
which names the event's `id`, the attribute, and the reason, and never the organization or the aggregate id
(telemetry carries the aggregate type only).

The partition then stops, as ADR 0007 decides for any batch that can never be published: retried, logged, counted, and
visible as lag. Nothing is skipped, and nothing of the batch is published. The check makes the reason clear, and
keeps a prefix of the batch from being published again on every retry. The README lists the rules, so an application
can keep its ids and types inside them.

### Delivery

- At least once, as ADR 0007. A relay that publishes again after losing a claim is de-duplicated by JetStream within
  `DuplicateWindow`; after it, a consumer de-duplicates on `id`, as before.
- Each stream keeps its version order. All event types of an aggregate share a JetStream partition when their rows
  have no `partitionkey` and their types share `{domain}.{entity}`, and then they stay in order across event types
  too. A row's own `partitionkey` puts it in its key's partition, and a consumer orders by `aggregateversion`.
- A consumer subscribes to one Orleans stream per event type and aggregate, or reads the subjects directly.

## Alternatives

- **Reuse the Orleans Streams publisher with #52's two seams as they were.** Rejected: it got its streams as streams
  of `object`, which fails beside any consumer of the same stream in the process (see
  [Through Orleans Streams](#through-orleans-streams)). The item seam is typed instead.
- **Publish straight to JetStream**, with the NATS client and no Orleans. Rejected for now: it needs no cluster client
  in the relay's host, but the provider's subject, partition, header, and envelope rules are internal, so Cairn would
  copy them, and they'd drift. It's worth taking up again if the provider makes them public.
- **An adapter package in the provider's repository.** Rejected: the mapping is from Cairn's `RelayedEvent`, so it
  would depend on Cairn's relay, and be tested away from the fixtures and the relay it serves.
- **A documented mapping that the application writes.** Rejected: every application would write the same mapping and
  the same checks, untested.
- **Skip an event that can't be published, or park it.** Rejected, as in ADR 0007: an event set aside is one a consumer
  never sees in order. An application that wants that builds it into its own publisher.
- **A `TypePrefix` of the relay's own.** Rejected: the provider has one already, and two could disagree, which would
  stop every partition.
- **A default `partitionkey` from the aggregate type**, so every event of an aggregate shares a partition whatever its
  `type`. Rejected: it isn't the provider's default, and a consumer that computes the key the provider's way would
  disagree.
- **Replace a stored `partitionkey` with the default.** Rejected: a row is published as stored.
- **Check the rules in the silo, when an event is raised.** Rejected for now: the silo would know NATS's rules, and
  the relay's package would depend on the core package.

## Consequences

- **Six packages.** `AGENTS.md`, [Build](../agents/build.md), [Commands](../agents/commands.md),
  [`docs/design.md`](../design.md), the README, `Solution.slnx`, and the workflows gain the NATS package and its unit
  tests.
- **New runtime dependencies, for that package's users only:** `Escendit.Orleans.Streaming.Nats`,
  `CloudNative.CloudEvents`, and through the provider `CloudNative.CloudEvents.SystemTextJson`, `NATS.Client.Core`, and
  `NATS.Client.JetStream`, all Apache-2.0. The integration tests gain `Testcontainers.Nats` (MIT) and a NATS image,
  pinned by digest.
- **The relay's host needs the NATS stream provider**, through a cluster client or a silo, and its NATS connection.
- **Events whose ids, organizations, or types break the subject rules can't be relayed to NATS**, and stop their
  partition until they're fixed. So do rows without `dataschema`. The README says so.
- **The provider's envelope validator is internal**, so the unit tests check the mapping against the provider's
  public mapper, and the integration tests check that the provider accepts every fixture. escendit/orleans-streaming-nats#74
  asks for it to be public; the unit tests use it once it is.
- **The Orleans Streams publisher's streams are typed.** A consumer of its default subscribes with
  `GetStream<RelayedEvent>`, not `GetStream<object>`, and `OrleansStreamPublisherOptions.ItemMapper` is gone: a
  provider with its own item type uses `OrleansStreamJournalEventPublisher<TItem>`. Neither has shipped.
- ADR 0007's wire format gains `raisedat` and `recordedat` on NATS only. The Orleans Streams publisher's default,
  `RelayedEvent` itself, already carries both.
