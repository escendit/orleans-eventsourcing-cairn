# Performance

Use this guide when there's a measured or reported slowdown, a hot path named in an issue or PR (the append path,
reading and folding a long journal, upcasting), or an explicit request to benchmark or trace. Not as a routine scan
on every change.

## Rules

- **Measure, don't estimate.** A `perf(<scope>)` change has measured before and after numbers in the PR description,
  from BenchmarkDotNet or a trace. Both sides are measured the same way, and the setup (runtime, job, hardware,
  PostgreSQL version) is stated. No numbers, no merge.
- **Behaviour doesn't change.** Every test stays green. If the changed path has no test, add one first. Benchmarks
  don't replace tests.
- **Never trade a contract for speed.** Stored data stays exactly as it is: no `jsonb` for `data`, no rewritten
  events, no skipped upcasters, no weaker conflict detection, no lost time precision (see [Orleans](orleans.md)).
- **Never trade a guarantee for speed** in the build: no `RunAnalyzers=false`, no lower `TreatWarningsAsErrors` or
  analyzer severity, no `NoWarn`, no weaker NuGet audit, no dropped lock files or `--locked-mode`, no skipped tests,
  and no removed Orleans code generation.
- **Time** in the packages comes from the injected `TimeProvider`. `Stopwatch` is only for benchmarks.
- **Read-only by default:** an agent edits code for performance only after the user confirms the change.

## Benchmarks

- Benchmarks live in `benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks`, not under `tests/`, and
  aren't test projects. CI builds them and never runs them.
- Benchmarks that need PostgreSQL start it with Testcontainers, using the image pinned in the integration tests.
- [Benchmarks](../benchmarks.md) describes what each benchmark measures, and holds a first set of results.
- BenchmarkDotNet and diagnostic tools are pinned like every other dependency (see [Dependencies](dependencies.md)).
  Never download and run an unpinned profiler.
- Results, traces, and dumps go to a `mktemp -d` directory outside the repository, are never committed, and are
  deleted after the analysis. Run them with the command in [Commands](commands.md#benchmarks).

## Slow builds

A build that fails isn't a performance problem: fix it. For a build that works but is slow:

- Measure a clean build and an incremental (no-change) build, before and after, the same way. A speed-up is a
  `build(<scope>)` change (`ci(<scope>)` for a workflow-only change) with those numbers in the PR.
- **Binlogs** record environment variables and every property value, so they can contain secrets. So can text logs
  replayed from them. Write them only to a `mktemp -d` directory, never commit, upload, or attach them, and delete
  them afterwards.
