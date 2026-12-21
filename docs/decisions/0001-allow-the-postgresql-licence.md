# 0001. Allow the PostgreSQL licence

- Status: Accepted
- Date: 2026-12-21
- Issue: #6

## Context

The journal store in `Escendit.Orleans.EventSourcing.Cairn.PostgreSQL` is built on Npgsql (#2). Npgsql is the
open-source .NET data provider for PostgreSQL, and the one the PostgreSQL providers of Entity Framework Core and
FluentMigrator build on. Npgsql 11.0.0 declares the licence expression `PostgreSQL`. The
`Escendit.Orleans.EventSourcing.Cairn.PostgreSQL` package references Npgsql, so Npgsql ships with it as a dependency.

The shared licence allow-list (`escendit/keystone`, vendored to `.keystone/licenses/allow-list.txt`) doesn't list
`PostgreSQL`. So the dependency review in `dependency-review.yml` rejects Npgsql, and it will reject every Npgsql
update.

The PostgreSQL Licence is OSI-approved and permissive, close to MIT and BSD-2-Clause. It lets anyone use, copy,
modify, and distribute the software for any purpose, without fee. Its one condition is that the copyright notice
and the licence's paragraphs appear in all copies, and it disclaims warranty and liability. It has no copyleft and
no patent clause, and it doesn't restrict the licence of the work that uses it. So it's compatible with Cairn's
Apache-2.0 licence. `PostgreSQL` is a current SPDX identifier, in `.keystone/licenses/spdx-ids.txt`.

## Decision

Ask `escendit/keystone` to add `any PostgreSQL` to the allow-list. Once keystone has it, bump `keystone.lock.json`
and run `scripts/sync-keystone.sh`. The dependency review takes the new list from `.keystone/` without a change to
the workflow.

## Alternatives

- **An exemption for Npgsql in this repository** (`allow-dependencies-licenses: pkg:nuget/Npgsql` in
  `dependency-review.yml`). Rejected: the allow-list applies to code, and the packages ship Npgsql as a dependency.
  Exemptions exist only for tools that run in CI and don't ship (see `docs/agents/dependencies.md` → Licences). An
  exemption for code would widen the shared list in one repository without the keystone review.
- **`unmodified PostgreSQL`.** Rejected as unnecessary: the licence puts no condition on modified copies that it
  doesn't put on unmodified ones, unlike MPL-2.0. A narrower condition would only make sense if keystone wanted one
  for every licence of this kind.
- **Another PostgreSQL provider.** Rejected: there's no maintained open-source alternative to Npgsql for .NET, and
  the commercial providers would make Cairn's users pay for a licence and depend on closed-source code.
- **Leave the dependency review red, or not required.** Rejected: it would hide every real licence finding in this
  repository behind a known failure.

## Consequences

- Every Escendit repository may take dependencies under the PostgreSQL Licence. This isn't limited to Npgsql.
- Until the keystone change is merged and the pin is bumped, `Review dependencies` fails on a pull request that adds
  Npgsql or changes its version. That includes the pull request that adds the workflow (#6).
- Nothing in the packages changes. Npgsql's licence travels with its own NuGet package, and Cairn doesn't copy any of
  its code.
