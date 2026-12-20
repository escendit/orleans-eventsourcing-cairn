# Security Policy

## Supported Versions

Only the latest released versions of the Cairn packages receive security fixes:

- `Escendit.Orleans.EventSourcing.Cairn`
- `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`
- `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`

The three packages share one version, which follows the Orleans version they are built against (for example `10.4.2`,
or `10.4.2.1` for a re-release against the same Orleans version).

## Reporting a Vulnerability

Please **do not** open a public issue for security vulnerabilities.

Report vulnerabilities privately through GitHub's
[private vulnerability reporting](https://github.com/escendit/orleans-eventsourcing-cairn/security/advisories/new).

Include as much of the following as you can:

- affected package version(s) and Orleans / PostgreSQL versions,
- a description of the issue and its impact,
- steps to reproduce or a proof of concept.

We will acknowledge the report, investigate, and coordinate a fix and disclosure with you.
