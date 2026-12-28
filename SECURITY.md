# Security Policy

## Supported Versions

Only the latest released versions of the Cairn packages receive security fixes:

- `Escendit.Orleans.EventSourcing.Cairn`
- `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL`
- `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL.Migrations`
- `Escendit.Orleans.EventSourcing.Cairn.Relay`
- `Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL`
- `Escendit.Orleans.EventSourcing.Cairn.Relay.Nats`

The six packages share one version, which follows the Orleans version they are built against (for example `10.4.2`,
or `10.4.2.1` for a re-release against the same Orleans version).

A release candidate (for example `10.4.2-rc.1`) receives no fixes once its stable version (`10.4.2`) is released.
Move to the stable version.

## Verifying Packages

Every GitHub release carries build provenance and SBOM attestations for its packages. How to verify them is in the
README, under [Verifying a package](README.md#verifying-a-package).

## Reporting a Vulnerability

Please **do not** open a public issue for security vulnerabilities.

Report vulnerabilities privately through GitHub's
[private vulnerability reporting](https://github.com/escendit/orleans-eventsourcing-cairn/security/advisories/new).

Include as much of the following as you can:

- affected package version(s) and Orleans / PostgreSQL versions,
- a description of the issue and its impact,
- steps to reproduce or a proof of concept.

We will acknowledge the report, investigate, and coordinate a fix and disclosure with you.
