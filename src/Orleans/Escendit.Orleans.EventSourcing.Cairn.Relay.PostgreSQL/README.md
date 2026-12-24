# Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL

The PostgreSQL provider of `Escendit.Orleans.EventSourcing.Cairn.Relay`: the transaction horizon strategy, which reads
the committed events of each journal table in order without ever skipping one, with its checkpoints, its leases, and
its startup checks, on Npgsql. The tables and rights come from
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

**In development for version 2.** This package doesn't hold the strategy yet. The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md).
