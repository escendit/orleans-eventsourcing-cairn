---
core: dotnet-test/scaffold-dotnet-test-project
binding-revision: "1"
mode: extend
---

# Repository test project layout (escendit/orleans-eventsourcing-cairn)

This overlay binds the vendored `dotnet-test/scaffold-dotnet-test-project` skill to the rules
of this repository. The rules themselves live in
[`docs/agents/testing.md`](../../../docs/agents/testing.md),
[`docs/agents/build.md`](../../../docs/agents/build.md), and
[`docs/agents/dependencies.md`](../../../docs/agents/dependencies.md). When this file and those
guides disagree, the guides win. Report the conflict instead of choosing silently.

## Existing projects first

The repository already has its test projects:

- `tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests` (unit tests for all three
  packages);
- `tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests` (integration tests,
  with `Microsoft.Orleans.TestingHost` and PostgreSQL in Testcontainers).

Add tests to these projects. Create a new test project only when the task asks for one, for
example for a new package under `src/`, and repair an existing one only when its build or
discovery is broken.

## Framework

- `Directory.Build.props` treats every project whose name ends in `Tests` as a test project
  and adds `xunit.v3.mtp-v2` (xUnit v3 on Microsoft.Testing.Platform v2), `coverlet.MTP`, and
  the xUnit analyzers. Don't add them to the project file again.
- `dotnet test` runs in native MTP mode through the root `global.json`. Keep the executable
  output and runner selection that `xunit.v3` needs.
- Assertions use xUnit's built-in `Assert`. No assertion library without an agreed issue first.
- The generic `dotnet new xunit` template emits xUnit 2 packages. Create the project as a
  minimal SDK project instead, like the existing ones. Never create xUnit 2 references and
  rewrite them.

## Layout and names

- Unit tests: `tests/<Namespace>/<Project>.Tests/<Project>.Tests.csproj`, mirroring the project
  under test in `src/<Namespace>/<Project>`.
- Integration tests: a separate `tests/<Namespace>/<Project>.IntegrationTests` project, so unit
  tests run on their own.
- The root namespace and assembly name are `<Project>.Tests` (or `.IntegrationTests`). Folders
  mirror the source folders, and test classes are `<TypeUnderTest>Tests`.
- Test methods are named `Given_<Context>_When_<Action>_Then_<ExpectedResult>`. `.editorconfig`
  turns CA1707 off under `tests/` for that; don't turn it off anywhere else.
- Reference the project under test with a relative `ProjectReference`, like the existing test
  projects. A new package under `src/` adds the test project to its `InternalsVisibleTo`.
- Add the project to `Solution.slnx`, so `dotnet test` from the root discovers it.

## Packages

- Versions come only from `Directory.Packages.props` (central package management, exact
  versions). Never put a `Version` on a `PackageReference` in the project file. Every
  `Microsoft.Orleans.*` package uses `$(OrleansVersion)`.
- Commit the project's `packages.lock.json`. Run `dotnet restore` (without `--locked-mode`)
  once to create it; CI restores with `--locked-mode`.
- `nuget.config` maps every package to nuget.org. Don't add another source.
- Mocks: fakes come first. NSubstitute, with `NSubstitute.Analyzers.CSharp`, only when a test
  needs a mock and the PR proposes it.

## Never add

- `Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`, or other VSTest-only packages.
- xUnit v2 (`xunit`, `xunit.core`, `xunit.assert` 2.x).
- FluentAssertions, Shouldly, AwesomeAssertions, or any other assertion library without an
  agreed issue.
- Moq or FakeItEasy.
- `coverlet.collector`, `coverlet.msbuild`, or `Microsoft.Testing.Extensions.CodeCoverage`.
- A `NoWarn`, a lower `NuGetAuditLevel`, or a looser `rollForward` to get the project building.

## Missing baseline

If `Directory.Build.props`, `Directory.Packages.props`, `nuget.config`, or `Solution.slnx` is
missing or broken, report it and stop. Don't invent a baseline inside the test project.
