# Commands

Every command an agent needs, run from the repository root. Use these, and don't infer others from READMEs, project
files, or scripts. If a command you need isn't here, report it as a blocker instead of guessing, and propose adding
it here.

The SDK is pinned by `global.json` (.NET 10). If it's missing, report it. Don't change `global.json`.

## Build and test

```sh
dotnet restore --locked-mode    # exactly what the committed lock files say, as CI does
dotnet build -c Release         # warnings are errors
dotnet test                     # Microsoft.Testing.Platform runner, configured in global.json
dotnet pack -c Release -o "$(mktemp -d)"   # the six packages, written outside the repository
```

The full local gate:

```sh
dotnet restore --locked-mode && dotnet build -c Release && dotnet test -c Release --no-build
```

After changing a dependency, restore without `--locked-mode` once and commit the lock files (see
[Dependencies](dependencies.md)).

Test commands use native Microsoft.Testing.Platform (MTP) mode: no positional project path, and no `--`.

```sh
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests              # unit tests
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Generators.Tests   # generator and analyzer
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.Tests        # the relay's unit tests
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.PostgreSQL.Tests   # and its provider's
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Relay.Nats.Tests   # and its NATS publisher's
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests   # integration tests
dotnet test --solution Solution.slnx -c Release --list-tests --no-build                     # discovery check
```

The default run skips the on-demand tests, `[Fact(Explicit = true)]` (see [Testing](testing.md#kinds-of-tests)).
Run them locally when the code they cover changes, with xUnit's `--explicit` option: `on` runs them with the others,
`only` runs them alone.

```sh
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests --explicit only
```

The discovery check doesn't build, so run it after `dotnet build -c Release`.

## Integration tests

The integration tests start PostgreSQL with Testcontainers, in an assembly fixture (`PostgreSqlContainerFixture`)
that every test of the project uses. So every integration test needs a container runtime, even one that never
connects to PostgreSQL. Without one, they all fail with `DockerUnavailableException`. Report that as **blocked**, not
failed (see [Testing](testing.md#writing-and-fixing-tests-with-agents)).

Testcontainers finds Docker by itself. With rootless Podman, point it at the Podman socket and turn Ryuk off:

```sh
systemctl --user enable --now podman.socket   # once, if the socket isn't running yet
DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.IntegrationTests
```

Without Ryuk, a killed test run can leave the PostgreSQL container running. Find it with `podman ps -a`, and remove
only that container with `podman rm -f <id>`.

## Coverage

`coverlet.MTP` is in every test project (`Directory.Build.props`). To collect coverage the way CI will, with the
reports written outside the repository:

```sh
dotnet test --project tests/Orleans/Escendit.Orleans.EventSourcing.Cairn.Tests -c Release \
  --results-directory "$(mktemp -d)" --coverlet --coverlet-output-format opencover \
  --coverlet-include '[Escendit.Orleans.EventSourcing.Cairn*]*' \
  --coverlet-exclude '[Escendit.Orleans.Streaming.Nats]*' --coverlet-exclude-by-attribute GeneratedCodeAttribute
```

`--coverlet-include` keeps the six packages and drops the test assemblies. `--coverlet-exclude` replaces coverlet's
default excludes, which, for a project that references `Escendit.Orleans.Streaming.Nats`, hold `[Escendit.Orleans.*]*`
and so drop every Cairn assembly. `--coverlet-exclude-by-attribute` drops generated code (Orleans and
System.Text.Json source generation mark it). Use the same options for every test project, the integration tests
included.

## Agent runs

An agent's scoped run in a fix cycle restores once, narrows the scope with an xUnit v3 filter, and sets the expected
test count:

```sh
dotnet restore --locked-mode
dotnet test --project tests/Orleans/<Project>.Tests --no-restore \
  --filter-class <Namespace>.<TypeUnderTest>Tests \
  --minimum-expected-tests <n> --results-directory <TESTAGENT_DIR>/results
```

Use `--filter-class`, `--filter-method`, `--filter-trait "Key=Value"`, or one `--filter-query`. Never the VSTest
`--filter`. `<TESTAGENT_DIR>` is a `mktemp -d` directory outside the repository.

## Benchmarks

```sh
dotnet run -c Release --project benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks -- \
  --filter '*' --artifacts "$(mktemp -d)"
```

Benchmarks only run when [Performance](performance.md) asks for them. Their results stay outside the repository.
They start PostgreSQL with Testcontainers, so they need a container runtime, as the integration tests do. With rootless
Podman:

```sh
DOCKER_HOST=unix://$XDG_RUNTIME_DIR/podman/podman.sock TESTCONTAINERS_RYUK_DISABLED=true \
  dotnet run -c Release --project benchmarks/Orleans/Escendit.Orleans.EventSourcing.Cairn.Benchmarks -- \
  --filter '*' --artifacts "$(mktemp -d)"
```

Use `--filter '*ActivationBenchmarks*'` for one class, and `--job dry` to check that they all run. What each one
measures, and the baseline results, are in [Benchmarks](../benchmarks.md).

## Scripts

The scripts need `bash`. Each one's own requirements are in its header comment.

### Commit messages

```sh
pre-commit install                                                            # once per clone: Betterleaks and commit-msg hooks
scripts/check-commit-message.sh --title "feat(journal): add the append path"  # a PR title
scripts/check-commit-message.sh --strict --title "<title>"                   # a PR title, like CI
scripts/check-commit-message.sh .git/COMMIT_EDITMSG                          # a message file
scripts/tests/check-commit-message.test.sh                                   # the checker's tests
```

### Secrets

```sh
pre-commit run betterleaks                                  # staged changes
betterleaks git . --config .gitleaks.toml --redact          # full history, like CI
```

### Deployment details

The deny-list is the `DENY_LIST` Actions secret (see [Security → Deployment details](security.md#deployment-details)).
Locally, keep a copy outside the repository:

```sh
scripts/check-deny-list.sh --list <file>                     # tracked files' content and paths
scripts/check-deny-list.sh --list <file> --range main..HEAD  # and the messages of your commits
scripts/tests/check-deny-list.test.sh                        # the checker's tests (no network)
```

### Versions and releases

```sh
scripts/tests/package-version.test.sh   # needs the pinned SDK; evaluates the projects, no restore or build
scripts/tests/release-check.test.sh     # needs git and jq; no network
```

The release SBOM uses the CycloneDX tool pinned in `.config/dotnet-tools.json`, one per package (the solution would
add the test dependencies). To generate one locally, after a restore, outside the repository:

```sh
dotnet tool restore
dotnet tool run dotnet-CycloneDX -- src/Orleans/<Package>/<Package>.csproj \
  --output "$(mktemp -d)" --output-format Json --disable-package-restore
```

### Agent guidance

```sh
scripts/check-agents-md-size.sh              # AGENTS.md plus nested files fit in 32,768 bytes
scripts/tests/check-agents-md-size.test.sh   # its tests (no network)
```

### Vendored files

Keystone (the licence allow-list and its check) and the agent skills need `git`, `jq`, and network access to GitHub;
the agent skills also need `curl` and `tar`.

```sh
scripts/sync-keystone.sh                   # re-vendor .keystone/ from keystone.lock.json
scripts/sync-keystone.sh --check           # fail if .keystone/ drifted
scripts/tests/sync-keystone.test.sh

scripts/sync-agent-skills.sh               # re-vendor everything in .agents/vendor.lock.json
scripts/sync-agent-skills.sh --check       # fail if vendored files or generated copies drifted
scripts/tests/sync-agent-skills.test.sh
scripts/check-skill-overlays.sh            # fail if an overlay no longer binds its skill (no network)
scripts/tests/check-skill-overlays.test.sh
```

The `find-untested-sources` Roslyn engine is a vendored file-based app. It needs the pinned SDK and nuget.org:

```sh
dotnet run --no-cache .agents/skills/find-untested-sources/scripts/Find-UntestedSources.cs -- .   # pair sources and tests
dotnet restore .agents/skills/find-untested-sources/scripts/Find-UntestedSources.cs --force-evaluate   # regenerate its lock file
scripts/tests/find-untested-sources.test.sh
```
