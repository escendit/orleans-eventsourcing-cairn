# Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL

The PostgreSQL provider of `Escendit.Orleans.EventSourcing.Cairn.Relay`: the transaction horizon strategy, which reads
the committed events of each journal table in order without ever skipping one, with its checkpoints, its leases, and
its startup checks, on Npgsql. The tables and rights come from
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

```csharp
services.AddNpgsqlDataSource(relayConnectionString, serviceKey: "relay-db");   // the relay's own role
services.AddCairnRelay("orders-to-streams", relay => relay
    .WithPublisher<OrleansStreamJournalEventPublisher>()
    .UsePostgreSql("relay-db", postgres => postgres.UseTransactionHorizon(options =>
        options.AggregateTypes = ["sales.order"])));                          // or leave empty for every type
```

- Each aggregate type is read from its table, below `pg_snapshot_xmin(pg_current_snapshot())`, in
  `(transaction_id, position)` order: an event that commits after a later one is waited for, never skipped. The
  order is one stable order per aggregate type (`RelayOrdering.PerPartition`), each stream in version order.
- A long transaction anywhere on the server holds the horizon back: the relay is late, never wrong.
- Each aggregate type is claimed with a session advisory lock, on a connection of its own, which also reads and
  writes the checkpoints in `relays.checkpoints`. Use a session connection to the primary: a pooler that hands out
  connections per transaction, such as PgBouncer in transaction mode, breaks the lock. A lock key is a 32-bit hash of
  the relay's name and the aggregate type; two types of one relay whose keys collide are refused, and a collision
  across two relays only makes one wait while the other holds its claim.
- It polls with backoff (`PollMinDelay` to `PollMaxDelay`), with no `LISTEN`/`NOTIFY`.
- Grant the relay's role with `Create.RelayAccess` in your migrations, and run Cairn's migrations first.
- Its startup checks find, as errors, a table, a column, `relays.checkpoints`, a right, or a schema version the relay
  needs and doesn't have, naming the aggregate type: run `Create.RelayAccess` again for a table created after it ran.
  A missing or invalid `<table>_relay_idx` is a warning. Rights beyond what it needs follow `PrivilegeCheck`: `Warn`
  (the default), `Fail`, or `Off`.
- It measures what holds the horizon back, for each aggregate type it holds: `cairn.relay.horizon.held_event.age`, and
  `cairn.relay.horizon.transaction.age`, which needs `pg_read_all_stats` to see other roles' transactions. That right
  is optional, and never granted by `Create.RelayAccess`.

**In development for version 2.** The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md).
