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
        options.AggregateTypes = ["sales.order"])));                          // or leave empty for every opted-in type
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
- It reads only the aggregate types opted in with `Create.RelaySource` in your migrations, which adds the relay's
  column and index to the journal table: with `AggregateTypes` empty, every one of them, and one opted in later from
  its next read of the catalog, from its first event. Grant the relay's role with `Create.RelayAccess`, and run
  Cairn's migrations first. For a table that already holds many events, call `Create.RelaySource` in a migration
  marked `TransactionBehavior.None`, so its index is built concurrently while appends go on.
- Its startup checks find, as errors, a table, a column, `relays.checkpoints`, a right, or a schema version the relay
  needs and doesn't have, naming the aggregate type: run `Create.RelayAccess` again for a table created after it ran.
  A type listed in `AggregateTypes` that isn't opted in is an error that names `Create.RelaySource`. A missing or
  invalid `<table>_relay_idx` is a warning. Rights beyond what it needs follow `PrivilegeCheck`: `Warn`
  (the default), `Fail`, or `Off`.
- It measures what holds the horizon back, for each aggregate type it holds: `cairn.relay.horizon.held_event.age`, and
  `cairn.relay.horizon.transaction.age`, which needs `pg_read_all_stats` to see other roles' transactions. That right
  is optional, and never granted by `Create.RelayAccess`. It measures at most once per `PollMaxDelay`, on the claim's
  connection: after a read, and while a publish is retried, so the gauges stay current while the broker is down.

**In development for version 2.** The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md)
and [ADR 0009](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0009-make-the-relays-schema-opt-in-per-aggregate-type.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md): see [Running the relay](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#running-the-relay),
the [transaction horizon's options](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md#transactionhorizonoptions), and
[Upgrading from version 1](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/upgrading.md#opting-an-aggregate-type-in-to-the-relay).
