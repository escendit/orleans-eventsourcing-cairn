#!/usr/bin/env bash
# Regression tests for the vendored find-untested-sources Roslyn engine.
#
# docs/agents/testing.md makes the engine the required pairing tool for agent test research. It's a
# .NET file-based app, so it picks up Directory.Build.props, Directory.Packages.props,
# nuget.config, and .editorconfig from the repository. These tests make sure the
# repository's NuGet baseline can't silently stop it from restoring or running.
#
# Each test copies the working tree (tracked and untracked, not ignored files) into a
# fresh temporary root and runs there, with an empty NuGet package cache so package
# source mapping is really exercised. The working tree is never modified.
#
# Needs the .NET SDK pinned in global.json, jq, and network access to the NuGet sources.
#
# Ported unchanged from escendit/orleans-streaming-nats
# (scripts/tests/find-untested-sources.test.sh @ 79a853a), which ported it from
# escendit/platform @ 85096da. The fixture follows this repository's layout: unit and
# integration test projects only. Test names and helpers follow the shell conventions in
# docs/agents/build.md -> Shell scripts.
#
# Usage: scripts/tests/find-untested-sources.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1

SCRIPT=".agents/skills/find-untested-sources/scripts/Find-UntestedSources.cs"
LOCK=".agents/locks/Find-UntestedSources.cs.packages.lock.json"

passed=0
failed=0
ROOT=""
FIXTURE=""
OUT=""
STATUS=0

# Copies the working tree into a fresh $ROOT and creates a fresh fixture in $FIXTURE.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  local file
  while IFS= read -r -d '' file; do
    # Skip files deleted in the working tree but still tracked.
    [[ -e "$REPO_ROOT/$file" || -L "$REPO_ROOT/$file" ]] || continue
    mkdir -p "$ROOT/$(dirname "$file")"
    cp -P "$REPO_ROOT/$file" "$ROOT/$file"
  done < <(git -C "$REPO_ROOT" ls-files -z --cached --others --exclude-standard)
  create_fixture
}

# A throwaway repository with three source files and one project of each test kind
# that docs/agents/testing.md names: <Project>.Tests and <Project>.IntegrationTests. The unit test
# project references xunit.v3 the way Directory.Build.props adds it.
create_fixture() {
  FIXTURE="$(mktemp -d "$WORK/fixture.XXXXXX")"
  local src="$FIXTURE/src/Foo/Escendit.Foo"
  local unit="$FIXTURE/tests/Foo/Escendit.Foo.Tests"
  local integration="$FIXTURE/tests/Foo/Escendit.Foo.IntegrationTests"
  mkdir -p "$src" "$unit" "$integration"

  echo '<Project Sdk="Microsoft.NET.Sdk" />' > "$src/Escendit.Foo.csproj"
  echo 'namespace Escendit.Foo; public sealed class Bar { }' > "$src/Bar.cs"
  echo 'namespace Escendit.Foo; public sealed class Baz { }' > "$src/Baz.cs"
  echo 'namespace Escendit.Foo; public sealed class Qux { }' > "$src/Qux.cs"

  cat > "$unit/Escendit.Foo.Tests.csproj" << 'EOF'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <PackageReference Include="xunit.v3.mtp-v2" />
  </ItemGroup>
</Project>
EOF
  echo 'namespace Escendit.Foo.Tests; public sealed class BarTests { private readonly Bar _bar = new(); }' \
    > "$unit/BarTests.cs"

  echo '<Project Sdk="Microsoft.NET.Sdk" />' > "$integration/Escendit.Foo.IntegrationTests.csproj"
  echo 'namespace Escendit.Foo.IntegrationTests; public sealed class QuxTests { private readonly Qux _qux = new(); }' \
    > "$integration/QuxTests.cs"
}

# Writes $2 to $ROOT/$1, unless the repository already has that file: the real
# baseline always wins over the simulated one.
add_if_missing() {
  local file="$ROOT/$1"
  [[ -e "$file" ]] || printf '%s\n' "$2" > "$file"
}

# A strict NuGet baseline like the one docs/agents/build.md describes, for
# the root files that don't exist. This repository has all three, so the real files are
# used; the fallback keeps the test meaningful if one of them is ever removed.
add_strict_baseline() {
  add_if_missing Directory.Build.props '<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <GenerateDocumentationFile>true</GenerateDocumentationFile>
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <NuGetAuditLevel>moderate</NuGetAuditLevel>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
  </PropertyGroup>
</Project>'
  add_if_missing Directory.Packages.props '<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
  </PropertyGroup>
</Project>'
  add_if_missing nuget.config '<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org">
      <package pattern="Microsoft.CodeAnalysis.*" />
    </packageSource>
  </packageSourceMapping>
</configuration>'
}

# Runs dotnet with the given arguments from $ROOT, with an empty package cache.
# Captures output and status.
run_dotnet() {
  STATUS=0
  OUT="$(cd "$ROOT" && NUGET_PACKAGES="$(mktemp -d "$WORK/packages.XXXXXX")" \
    dotnet "$@" 2>&1)" || STATUS=$?
}

# Runs the engine on the fixture from the repository root, as docs/agents/testing.md
# tells researchers to.
run_engine() {
  run_dotnet run --no-cache "$SCRIPT" -- "$FIXTURE"
}

fail() {
  local message="$1"
  echo "    $message"
  echo "    exit status: $STATUS"
  printf '    output: %s\n' "${OUT//$'\n'/$'\n            '}"
  return 1
}

expect_status() {
  local expected="$1"
  [[ "$STATUS" -eq "$expected" ]] || fail "expected exit status $expected"
}

expect_output() {
  local expected="$1"
  grep -qF -- "$expected" <<< "$OUT" || fail "expected output to contain: $expected"
}

# Checks the engine's JSON report for the fixture: every test project kind is
# classified as a test project, and each source file is paired with its tests.
expect_fixture_report() {
  local json
  # The report is the JSON object on stdout; diagnostics are prefixed lines.
  json="$(sed -n '/^{/,/^}/p' <<< "$OUT")"
  [[ -n "$json" ]] || fail "expected a JSON report"
  jq -e '
    .counts == {source_files: 3, test_files: 2, untested_files: 1, paired_files: 2}
    and ([.untested[].source] == ["src/Foo/Escendit.Foo/Baz.cs"])
    and .source_to_tests["src/Foo/Escendit.Foo/Bar.cs"] == [
      "tests/Foo/Escendit.Foo.Tests/BarTests.cs"]
    and .source_to_tests["src/Foo/Escendit.Foo/Qux.cs"] == [
      "tests/Foo/Escendit.Foo.IntegrationTests/QuxTests.cs"]
  ' <<< "$json" > /dev/null || fail "unexpected JSON report"
}

# Vendored directories are never edited, not even by a restore or build output.
expect_vendored_tree_clean() {
  local stray
  stray="$(cd "$ROOT" && find .agents/skills .agents/plugins .agents/agents \
    \( -name '*.lock.json' -o -name bin -o -name obj \) -print 2> /dev/null || true)"
  [[ -z "$stray" ]] || fail "unexpected files in a vendored directory: $stray"
}

expect_committed_lock() {
  [[ -f "$ROOT/$LOCK" ]] || fail "expected a committed lock file at $LOCK"
}

run_test() {
  local name="$1" rc=0
  # Not inside an `if`: errexit is ignored in conditions, and the first failed
  # assertion must stop the test.
  set +e
  (
    set -e
    setup
    "$name"
  )
  rc=$?
  set -e
  if [[ "$rc" -eq 0 ]]; then
    echo "PASS $name"
    passed=$((passed + 1))
  else
    echo "FAIL $name"
    failed=$((failed + 1))
  fi
}

given_repository_as_is_when_running_engine_then_pairs_fixture() {
  run_engine
  expect_status 0
  expect_fixture_report
  expect_vendored_tree_clean
}

given_strict_nu_get_baseline_when_running_engine_then_pairs_fixture() {
  add_strict_baseline
  run_engine
  expect_status 0
  expect_fixture_report
  expect_vendored_tree_clean
}

# MSBuild looks up Directory.Build.targets separately from Directory.Build.props, so a
# scoped props file alone doesn't stop root targets from reaching the vendored engine.
given_strict_root_build_targets_when_running_engine_then_pairs_fixture() {
  add_if_missing Directory.Build.targets '<Project>
  <PropertyGroup>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
  </PropertyGroup>
</Project>'
  run_engine
  expect_status 0
  expect_fixture_report
  expect_vendored_tree_clean
}

given_committed_lock_file_when_restoring_in_locked_mode_then_succeeds() {
  expect_committed_lock
  add_strict_baseline
  run_dotnet restore "$SCRIPT" --locked-mode
  expect_status 0
  expect_vendored_tree_clean
}

given_stale_lock_file_when_restoring_in_locked_mode_then_fails_with_nu1004() {
  expect_committed_lock
  # Pretend the vendored script asked for another version when the lock was written.
  sed 's/"requested": "\[[^,]*, )"/"requested": "[0.0.1, )"/' "$ROOT/$LOCK" > "$ROOT/$LOCK.tmp"
  mv "$ROOT/$LOCK.tmp" "$ROOT/$LOCK"
  run_dotnet restore "$SCRIPT" --locked-mode
  expect_status 1
  expect_output "NU1004"
}

tests=(
  given_repository_as_is_when_running_engine_then_pairs_fixture
  given_strict_nu_get_baseline_when_running_engine_then_pairs_fixture
  given_strict_root_build_targets_when_running_engine_then_pairs_fixture
  given_committed_lock_file_when_restoring_in_locked_mode_then_succeeds
  given_stale_lock_file_when_restoring_in_locked_mode_then_fails_with_nu1004
)

if [[ $# -gt 0 ]]; then
  tests=("$@")
fi

for t in "${tests[@]}"; do
  run_test "$t"
done

echo
echo "$passed passed, $failed failed"
[[ "$failed" -eq 0 ]]
