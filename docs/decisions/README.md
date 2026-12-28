# Architecture decisions

One record per decision that shaped Cairn. When and how to write one is in
[`docs/agents/architecture-decisions.md`](../agents/architecture-decisions.md).

## Records

| Number | Title | Status |
| --- | --- | --- |
| [0001](0001-allow-the-postgresql-licence.md) | Allow the PostgreSQL licence | Accepted |
| [0002](0002-ship-a-journal-health-check.md) | Ship a journal health check | Accepted |
| [0003](0003-expose-the-schema-version-to-the-silo-role.md) | Expose the schema version to the silo role | Accepted |
| [0004](0004-store-snapshots-as-a-cache-of-state.md) | Store snapshots as a cache of state | Accepted |
| [0005](0005-name-the-journal-schema-journals.md) | Name the journal schema `journals` | Accepted |
| [0006](0006-prefix-the-aggregate-builders-methods-with-with.md) | Prefix the aggregate builder's methods with `With` | Accepted |
| [0007](0007-relay-the-journal-through-a-strategy.md) | Relay the journal through a strategy, starting with the transaction horizon | Accepted, partly superseded by 0009, amended by 0012 |
| [0008](0008-name-a-health-check-per-relay-and-read-open-transactions-optionally.md) | Name a health check per relay, and read open transactions only when granted | Accepted |
| [0009](0009-make-the-relays-schema-opt-in-per-aggregate-type.md) | Make the relay's schema opt-in, per aggregate type | Accepted |
| [0010](0010-report-a-relays-lag-until-it-catches-up.md) | Report a relay's lag until it catches up | Accepted |
| [0011](0011-give-the-state-a-typed-envelope.md) | Give the state a typed envelope | Accepted |
| [0012](0012-relay-the-journal-to-nats-jetstream.md) | Relay the journal to NATS JetStream through its Orleans stream provider | Accepted |

## Template

Copy this into `NNNN-<kebab-case-title>.md`:

```markdown
# NNNN. <Title>

- Status: Proposed | Accepted | Rejected | Superseded by NNNN
- Date: <yyyy-MM-dd>
- Issue: #<number>

## Context

What forces the decision: the problem, the constraints, and what we know.

## Decision

What we decided, in a few sentences.

## Alternatives

Each option considered, and why it lost.

## Consequences

What gets easier, what gets harder, and what has to change because of this decision.
```
