# 0002. Ship a journal health check

- Status: Accepted
- Date: 2026-12-22
- Issue: #13

## Context

The silo validates its journal when it starts (#13): the registrations, and under `CustomStorage` the tables, the
catalog rows, the columns, Cairn's schema version, and the silo role's rights. A failure stops the start, but a
warning (a role with more rights than it needs, a catalog row with no grain) doesn't, and an orchestrator has no way
to see either. The issue asks for the result to be available as a health check too.

A health check in .NET is an `IHealthCheck`, from `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`, and is
registered with `AddHealthChecks().AddCheck(...)`, from `Microsoft.Extensions.Diagnostics.HealthChecks`. Neither is in
Cairn's dependency graph today: Orleans 10.4.2 brings in `Microsoft.Extensions.Diagnostics`, but not the health checks.

Hosts built on `Escendit.AspNetCore.Diagnostics.HealthChecks` map `/.well-known/healthz/startup`, `/ready`, and
`/live` from the checks registered with each tag.

## Decision

The core package references `Microsoft.Extensions.Diagnostics.HealthChecks` (MIT, by Microsoft, the same release line
as the Microsoft.Extensions packages Orleans already brings in). `AddEventJournal()` registers one check,
`cairn-journal`, with the tags `startup` and `ready`.

The check reports the result of the startup validation, kept in memory: unhealthy until it has run, healthy when it
passed, degraded when it passed with warnings, and unhealthy when it failed. It doesn't query the database on each
probe.

## Alternatives

- **No dependency: expose the result as a Cairn type, and let the application wrap it in its own `IHealthCheck`.**
  Rejected: every application would write the same few lines, and the tags would differ from one to the next.
- **Reference `Escendit.AspNetCore.Diagnostics.HealthChecks`.** Rejected: it's host-side (it maps the endpoints, and
  doesn't define checks), it takes a framework reference on `Microsoft.AspNetCore.App`, which would pull ASP.NET Core
  into every silo, and its only release is `0.1.0-rc.0`, which a stable package can't depend on (NU5104). Hosts that
  use it pick Cairn's check up by its tags.
- **Only `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`.** Rejected: it has `IHealthCheck`, but not
  `AddHealthChecks()`, so Cairn couldn't register the check itself.
- **Probe the database on every health check.** Rejected for now: it would put load on the database at the probe's
  rate, and a probe that fails on a short outage would take a ready silo out of service. A live probe can be added
  later as a check of its own.
- **Defer the health check.** Rejected: the issue asks for it, and the warnings have nowhere else to go.

## Consequences

- Every silo using Cairn ships `Microsoft.Extensions.Diagnostics.HealthChecks`, and `AddEventJournal()` calls
  `AddHealthChecks()`, which is idempotent and registers the health check service. A host that maps no endpoint
  doesn't run it.
- The package is updated with the other Microsoft.Extensions packages, by Renovate.
- A degraded result doesn't stop the silo; the operator sees it on the `startup` and `ready` endpoints and in the log.
