---
core: dotnet-test/run-tests
binding-revision: "1"
mode: extend
---

# Repository test execution (escendit/orleans-eventsourcing-cairn)

This overlay binds the vendored `dotnet-test/run-tests` skill to the rules of this repository.
The rules themselves live in [`docs/agents/testing.md`](../../../docs/agents/testing.md) and
[`docs/agents/commands.md`](../../../docs/agents/commands.md). When this file and those guides
disagree, the guides win. Report the conflict instead of choosing silently.

## Platform and mode

- Every test project gets `xunit.v3.mtp-v2` (xUnit v3 on Microsoft.Testing.Platform v2) from
  `Directory.Build.props`, because its name ends in `Tests`.
- The root `global.json` pins the SDK and selects
  `"test": { "runner": "Microsoft.Testing.Platform" }`, so `dotnet test` runs in **native MTP
  mode**. Use the native MTP command shape: no positional path, no `--`.
- If the pinned SDK is missing, report it. Don't change `global.json` and don't fall back to
  another SDK.

## Commands

Run from the repository root:

```sh
dotnet test                                                                                  # everything in Solution.slnx
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests              # unit tests only
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests   # integration tests (containers)
dotnet test --solution Solution.slnx -c Release --list-tests --no-build                     # discovery check, after a Release build
```

- **Filters:** use the xUnit v3 MTP options `--filter-class`, `--filter-method`,
  `--filter-trait "Key=Value"`, or one `--filter-query`. Never the VSTest `--filter`, even
  though xUnit v3 accepts it.
- **Agent runs** (fix cycles, `test-engineer`, `code-testing-tester`): restore once with
  `dotnet restore --locked-mode`, then run the scoped command from
  [`docs/agents/commands.md` → Agent runs](../../../docs/agents/commands.md#agent-runs) with
  `--no-restore`, `--minimum-expected-tests <n>` (the plan's test count for that scope), and
  `--results-directory <TESTAGENT_DIR>/results`, outside the repository. Report the outcome as
  [`docs/agents/testing.md` → Writing and fixing tests with agents](../../../docs/agents/testing.md#writing-and-fixing-tests-with-agents)
  describes: passed, expected red, unexpected failure, regression, flaky, blocked, or build
  failure.
- **Unit tests first:** the integration tests need a container runtime and start PostgreSQL in
  Testcontainers. Run them when the task touches the journal store, the migrations, startup
  validation, or a grain on `Microsoft.Orleans.TestingHost`, or when it asks for them. Without
  a container runtime, report the integration run as **blocked**, not failed.
- **TRX and diagnostics:** use the MTP options (`--report-xunit-trx`, `--diagnostic`), not
  `--logger`. Don't add a package only for a local run.
- **Coverage:** every test project has `coverlet.MTP` (from `Directory.Build.props`). Collect
  coverage with `--coverlet` and the options in
  [`docs/agents/commands.md` → Coverage](../../../docs/agents/commands.md#coverage), with the
  reports in `<TESTAGENT_DIR>/results`. Don't add another coverage package.

## Never

- `vstest.console`, `--logger`, `--collect`, `--settings` with a `.runsettings` file, or any
  other VSTest-only switch.
- `--coverage` or `Microsoft.Testing.Extensions.CodeCoverage`, whose licence isn't on the
  allow-list.
- Adding `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`, `coverlet.collector`, or
  `coverlet.msbuild` to get a run working.
- Skipping, filtering out (`--filter-not-*`, `[Trait]` exclusions), or deleting failing tests
  to get a green run, or retrying a failing test until it passes.
