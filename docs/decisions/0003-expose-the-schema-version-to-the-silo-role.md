# 0003. Expose the schema version to the silo role

- Status: Proposed
- Date: 2026-12-22
- Issue: #13

## Context

When a silo starts, it checks that Cairn's schema is at least the version its build needs (#13). The version is in
Cairn's own FluentMigrator version table, `public.cairn_version_info` by default, whose schema and name the
application sets with `JournalMigrationOptions`. The silo's role has no right on it: `Create.JournalTable` grants
`SELECT` and `INSERT` on the journal table, `USAGE` on the `journal` schema and the `journal.position` sequence, and
`SELECT` on the catalog `journal.aggregates`, and nothing else. The journal store's package doesn't know where the
version table is, since only the migrations package has the options.

## Decision

A new Cairn migration, `M20261222080453ExposeSchemaVersion`, creates the view `journal.schema_version`:

```sql
CREATE VIEW journal.schema_version AS SELECT max(version) AS version FROM <version schema>.<version table>;
```

The migration takes the version table's schema and name from `JournalMigrationOptions`, which FluentMigrator injects.
They're validated as simple identifiers, and quoted. The view runs with its owner's rights, the role that runs the
migrations, so a role that may read the view doesn't need a right on the version table. It reads the version table
live, so every later Cairn migration raises the version it reports without changing the view.

Grants:

- `Create.JournalTable(..., role)` grants `SELECT` on `journal.schema_version` with its other shared grants.
- The migration grants `SELECT` on the view to every role that already has `SELECT` on `journal.aggregates`: the roles
  of journal tables created before it, which would otherwise fail the startup check after the upgrade.
- `Down()` drops the view, and its grants with it.

`schema_version` becomes a reserved table name in the `journal` schema, like `aggregates` and `position`: the
aggregate type `schema.version` is rejected.

## Alternatives

- **The application grants `SELECT` on the version table, and the store's options name it.** Rejected: a manual step
  that every deployment must remember, the version table's location configured twice, in two packages, and a right on
  a table outside the `journal` schema.
- **A `SECURITY DEFINER` function that returns the version.** Rejected: `EXECUTE` is granted to `PUBLIC` by default, so
  every role could call it; and a security definer function needs a pinned `search_path` and more review than a view.
- **A single-row version table in the `journal` schema that every Cairn migration updates.** Rejected: a second copy of
  the version, kept in step by hand, which can drift from FluentMigrator's.
- **Skip the version check when the role can't read the version.** Rejected: an old schema is the failure the check
  is there for.

## Consequences

- No manual grant: a silo role granted by `Create.JournalTable`, before or after the upgrade, can read the version.
- The silo's role gets one more read-only right, on one row of non-sensitive data.
- Rolling Cairn's migrations back past `M20261222080453ExposeSchemaVersion` removes the view, and a silo of this build
  reports the schema as too old.
- The guides list the view with the other objects every journal table shares, and the startup check reads it.
