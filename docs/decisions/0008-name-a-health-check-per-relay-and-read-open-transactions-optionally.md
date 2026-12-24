# 0008. Name a health check per relay, and read open transactions only when granted

- Status: Accepted
- Date: 2026-12-24
- Issue: #53

## Context

[ADR 0007](0007-relay-the-journal-through-a-strategy.md) gives the relay a health check named `cairn-relay`. It says
the transaction horizon reports "the age of the oldest transaction holding it back". Its rights table gives the
relay's role `SELECT` on the journal, the catalog, and the schema version, and `SELECT`, `INSERT`, and `UPDATE` on
`relays.checkpoints`. Building them (#53) turned up two gaps:

- **One host can run several relays**, such as one per broker. Each has its own progress, its own startup checks,
  and its own lag. A single check would mix them. One relay's failure would hide the others' state, and a probe
  couldn't tell which relay is behind.
- **PostgreSQL hides other roles' transactions.** `pg_stat_activity` shows `xact_start` and `backend_xid` only for
  the role's own sessions, unless the role has the rights of `pg_read_all_stats`. The transactions that hold the
  horizon back are almost never the relay's own: they're the silo's, a migration's, or another database's. With
  only the rights ADR 0007 grants, the relay can't see them.

## Decision

- **One health check per relay**, named `cairn-relay:<relay name>`, with the tags `startup` and `ready`, as
  `cairn-journal` has. `AddCairnRelay` registers it. Relay names are already unique in a host.
- **The horizon reports two measures:**
  - `cairn.relay.horizon.held_event.age`: the age of the oldest committed event still held behind the horizon. It
    needs only the `SELECT` the relay already has, and is always reported.
  - `cairn.relay.horizon.transaction.age`: the age of the oldest transaction that holds an id, read from
    `pg_stat_activity` and `pg_prepared_xacts`. It's reported only for the transactions the role can see.
- **`pg_read_all_stats` is optional, and the operator's choice.** `Create.RelayAccess` never grants it, and the
  startup checks neither need it nor report it as an extra right. The README says what it adds: it's read-only, but
  server-wide, and it shows every session's query text.

## Alternatives

- **One `cairn-relay` check for every relay.** Rejected: a probe sees the worst relay only, and can't tell which
  relay is behind.
- **`Create.RelayAccess` grants `pg_read_all_stats`.** Rejected: a server-wide right that shows every session's
  query, which may hold data, is more than a relay needs to work.
- **Only the held event's age.** Rejected: it shows that the relay is held back, not by what. The transaction's age is
  what an operator acts on, where they allow it.
- **Only the transaction's age, with no grant.** Rejected: the relay would see no other role's transaction, so the
  measure would read as nothing while the horizon is stuck.

## Consequences

- A health probe or a dashboard selects relays by name, or all of them by the `ready` tag.
- The README's database roles, and the relay's grants in [Schema migrations](../agents/schema-migrations.md), list
  `pg_read_all_stats` as an optional grant, with what it exposes.
- ADR 0007 is unchanged: this record adds to its health check and telemetry, and doesn't supersede it.
