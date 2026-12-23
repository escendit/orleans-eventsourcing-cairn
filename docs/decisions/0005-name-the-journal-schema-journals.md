# 0005. Name the journal schema `journals`

- Status: Accepted
- Date: 2026-12-23
- Issue: #57

## Context

Cairn's first migration creates the schema `journal`, which holds the catalog `aggregates`, the sequence `position`,
the view `schema_version`, and one journal table per aggregate type. Version 2 adds a schema for snapshots, named
`snapshots` (ADR 0004, proposed in #56 for #46): plural, a single word, and not a PostgreSQL keyword. Next to it, a
singular `journal` that holds many journal tables reads as the odd one out.

Only `10.4.2-rc.1` has been released, a release candidate. A database created with it has a `journal` schema, and
Cairn's version table records both of its migrations as applied.

## Decision

The schema is named `journals`. `JournalSchema.Name` changes, and with it every statement the migrations, the store,
the eraser, and the startup validation run: `journals.aggregates`, `journals.position`, `journals.schema_version`,
`journals.sales_order`.

The first migration, `M20261221120000CreateJournal`, is edited to create `journals`; no migration renames the
schema. **A database created with `10.4.2-rc.1` isn't upgraded**: it has to be created again (or renamed by hand, with
`ALTER SCHEMA journal RENAME TO journals`, which keeps the grants, the `position` default, and the view). A silo of
this build that starts on such a database stops, as its startup validation finds no journal table. The release notes
of the next release candidate say so.

`journals` becomes the schema name the version table can't use, as `journal` was. `journal` is free again.

## Alternatives

- **Keep `journal`.** Rejected: it's the one singular name next to `snapshots` and the catalog `aggregates`, and it
  won't be cheaper to change after the first full release.
- **A Cairn migration that renames the schema**, `ALTER SCHEMA journal RENAME TO journals`. Rejected: it would keep
  release-candidate databases, at the cost of a migration in every database forever, which creates a schema only to
  rename it. Release candidates make no promise of an upgrade path. Once a full release is out, a change like this one
  needs that migration.

## Consequences

- Every SQL statement and every document that names the schema changes; telemetry names, the API, and the stored
  rows don't.
- Databases created with `10.4.2-rc.1` must be created again, or renamed by hand, before a silo of the next build
  starts on them.
- [ADR 0003](0003-expose-the-schema-version-to-the-silo-role.md) names the view `journal.schema_version`. It's
  accepted, so it isn't edited: the view is `journals.schema_version` from this decision on.
