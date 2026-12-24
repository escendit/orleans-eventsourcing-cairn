# Escendit.Orleans.EventSourcing.Cairn.Relay

The relay of `Escendit.Orleans.EventSourcing.Cairn`: it reads the stored events of the journal, in order, and
publishes them to a broker, at least once. It knows no database: a provider package, such as
`Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL`, brings the strategy that reads the journal.

**In development for version 2.** This package doesn't hold the relay yet. The design is in
[ADR 0007](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/docs/decisions/0007-relay-the-journal-through-a-strategy.md).

The documentation is in the [repository's README](https://github.com/escendit/orleans-eventsourcing-cairn/blob/main/README.md).
