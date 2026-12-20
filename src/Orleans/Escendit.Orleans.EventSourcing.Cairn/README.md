# Escendit.Orleans.EventSourcing.Cairn

An event journal for Orleans `JournaledGrain`s, used through the `CustomStorage` log-consistency provider. Events are
stored as CloudEvents, and upcasters bring old event versions up to date when they're read.

This package holds the grain base class, the upcaster pipeline, and the Orleans wiring. The journal store is in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`, and its migrations in
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`.

See the [repository](https://github.com/escendit/orleans-eventsourcing-cairn) for the documentation.
