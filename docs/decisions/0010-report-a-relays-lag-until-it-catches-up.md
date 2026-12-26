# 0010. Report a relay's lag until it catches up

- Status: Accepted
- Date: 2026-12-26
- Issue: #72

## Context

[ADR 0008](0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md) gives each relay a health
check, `cairn-relay:<relay name>`, that is degraded when a partition the instance holds is further behind than
`JournalRelayOptions.LagThreshold`. It measures the lag from the oldest event the relay has read and not yet
acknowledged. Acknowledging a batch clears the partition, and the next batch counts only once it's read, so the lag
is seen only while a batch is being published.

Behind a large backlog each batch publishes quickly, and most probes land between two batches. In #53's QA, a
backlog of 10,000 events, all over a second old, with `LagThreshold` at 1 ms, gave **Healthy 15,180 times and
Degraded 3,823 times**. A relay that's behind looks caught up four probes in five.

Two constraints shape the fix:

- The relay knows no database. How much a read returns, such as `TransactionHorizonOptions.BatchSize`, is the
  strategy's. A batch smaller than that size isn't a reliable sign of being caught up anyway: a backlog that's an
  exact multiple of it ends on a full batch, and the next read finds nothing and yields nothing.
- The health check reports what the relay found, and doesn't query the journal on each probe (ADR 0008).

## Decision

- **The strategy says whether more follows.** `RelayBatch` gets `HasMore`, an init-only `bool`, `false` by default:
  `true` when the strategy knew, as it read the batch, that more committed events follow it in the partition. A
  strategy that can't tell leaves it `false`.
- **The transaction horizon knows exactly.** It reads one row more than `BatchSize`, yields at most `BatchSize`, and
  sets `HasMore` when the extra row was there. The extra row isn't acknowledged, so the next read returns it again.
- **The lag lasts until the partition catches up.** For each partition it holds, the relay keeps a time the lag is
  measured from:
  - while a batch is read and not yet acknowledged, the `recorded_at` of its oldest event, as before, so a publish
    that keeps failing still shows as a lag that grows;
  - once a batch with `HasMore` is acknowledged, the `recorded_at` of its newest event, until the next batch is read;
  - once a batch without `HasMore` is acknowledged, or the partition is released, nothing: it's caught up.

  The health check reports the time since then, on every probe, while the relay is behind.

The newest acknowledged event is the published event closest in time to the ones still unread, so it's the nearest
estimate of the next one's age that needs no read. It isn't a bound: `recorded_at` is the time the event's
transaction started, and the horizon reads in transaction order, so an event from a long transaction may be older.
That difference is the horizon's own hold-back, which `cairn.relay.horizon.held_event.age` reports.

This adds to ADR 0008's health check and doesn't supersede it. The `cairn.relay.lag` histogram, from each event's
`recorded_at` to its publish, doesn't change.

## Alternatives

- **Keep the lag until a batch comes back smaller than the batch size.** Rejected: the relay doesn't know the batch
  size, and a backlog that's an exact multiple of it never yields a smaller batch, so the relay would look behind
  for good once it's idle.
- **Always report the `recorded_at` of the last event acknowledged.** Rejected: an idle relay's last event only gets
  older, so a relay that's caught up would turn degraded.
- **The claim reports its own lag**, such as a "behind since" on `IRelayClaim`. Rejected: a larger contract, and each
  strategy would measure and keep it up to date. A flag on the batch says the one thing the relay can't know.
- **Count no batch arriving within a while as caught up.** Rejected: it depends on poll delays and the publisher's
  speed, so the answer would be a guess.
- **Query the journal's head on each probe.** Rejected: ADR 0008's check doesn't query the journal, and the relay
  knows no database.

## Consequences

- `RelayBatch.HasMore` is part of the strategy contract. A strategy that sets it only when it knows keeps the health
  check right; one that never sets it reports the lag only while a batch is in flight, as before.
- The transaction horizon reads one more row per batch, which it reads again with the next batch.
- The README, `AddCairnRelay`'s documentation, and `JournalRelayOptions.LagThreshold` say what the lag measures.
