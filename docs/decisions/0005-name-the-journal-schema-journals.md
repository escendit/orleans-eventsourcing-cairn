# 0005. Name the journal schema journals

- Status: Proposed
- Date: 2026-12-23
- Issue: #57

## Context

Cairn's first migration, `M20261221120000CreateJournal`, creates the schema `journal`: the catalog `aggregates`, the
`position` sequence, the `schema_version` view, and one journal table per aggregate type. Version 2 (#45) adds the
schema `snapshots` ([ADR 0004](0004-store-snapshots-as-a-cache-of-state.md)), and the catalog is `aggregates`. Both
are plural, and a schema named `journal` beside `snapshots` reads as an inconsistency that every application, grant,
and query would carry for good.

Only one version has been released, the release candidate `10.4.2-rc.1`. The schema name is fixed: it isn't
configurable, and the store, the eraser, the startup validation, and every application's grants use it.

## Decision

The schema is named `journals`. The rename edits `M20261221120000CreateJournal` itself, through
`JournalSchema.Name`, instead of adding a migration that renames the schema. Every later migration,
`Create.JournalTable`, `Delete.JournalTable`, the store, the eraser, and the startup validation follow, since they all
take the name from `JournalSchema.Name`.

This is a one-time exception to the rule that a merged migration is never edited
([Schema migrations → Every migration has a `Down()`](../agents/schema-migrations.md#every-migration-has-a-down)).
It holds only because no stable version has been released.

A database created with `10.4.2-rc.1` isn't upgraded. Its version table already lists `20261221120000`, so the edited
migration never runs on it, and a silo of the new build finds no `journals` schema and stops. Such a database has to
be recreated, and the release notes say so.

## Alternatives

- **A new migration that runs `ALTER SCHEMA journal RENAME TO journals`.** Rejected: it keeps the old name in Cairn's
  history for good, and every new database would create `journal` only to rename it. The grants would survive the
  rename, but an application's own SQL that names `journal` would break anyway. All of it buys an upgrade path for a
  release candidate only.
- **Keep `journal`.** Rejected: the inconsistency with `snapshots` and `aggregates` is permanent once `10.4.2` ships,
  and changing it later needs the rename migration above, against real data.
- **Make the schema configurable.** Rejected: every grant, the startup validation, and the snapshot tables would have
  to carry the setting, for a name no deployment needs to choose.

## Consequences

- New databases get `journals`, and every name the guides, the README, and the design use is `journals.<object>`.
- A database created with `10.4.2-rc.1` must be recreated, and Cairn doesn't move its events. The release notes of
  the next version list the change under breaking changes.
- `JournalMigrationOptions.VersionTableSchemaName` can't be `journals`, and `journal` is no longer reserved.
- After the first stable release, a schema rename is a migration like any other change.
