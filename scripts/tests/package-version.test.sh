#!/usr/bin/env bash
# Tests for the package version in Directory.Build.props and Directory.Packages.props.
#
# The package version is $(OrleansVersion), or $(OrleansVersion).$(PackageRevision)
# for a re-release. A revision belongs to the Orleans version it was cut for
# ($(PackageRevisionOrleansVersion)), so the Orleans bump Renovate makes drops it
# without anyone clearing it.
#
# Each test evaluates the library project with MSBuild, with the versioning
# properties passed as global properties, so the tests don't depend on the
# committed versions. Nothing is restored or built, and the working tree is never
# modified.
#
# Needs the SDK pinned in global.json.
#
# Usage: scripts/tests/package-version.test.sh
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
PROJECT="$REPO_ROOT/src/Orleans/Escendit.Orleans.EventSourcing.Cairn/Escendit.Orleans.EventSourcing.Cairn.csproj"
PACKAGES_PROPS="$REPO_ROOT/Directory.Packages.props"
readonly MSBUILD_NO_LOGO="-nologo"
readonly VALIDATE_TARGET="ValidatePackageRevision"
readonly ORLEANS_VERSION="10.4.2"
readonly NEXT_ORLEANS_VERSION="10.4.3"
readonly VERSION_SUFFIX="rc.1"

passed=0
failed=0
OUT=""
STATUS=0

# Prints the library's Version for the given versioning properties.
# Arguments: OrleansVersion, PackageRevision, PackageRevisionOrleansVersion, and
# optionally VersionSuffix (a prerelease suffix such as rc.1).
run_version() {
  local orleans_version="$1"
  local revision="$2"
  local revision_orleans_version="$3"
  local version_suffix="${4:-}"
  STATUS=0
  OUT="$(dotnet msbuild "$PROJECT" "$MSBUILD_NO_LOGO" -getProperty:Version \
    "-p:OrleansVersion=$orleans_version" \
    "-p:PackageRevision=$revision" \
    "-p:PackageRevisionOrleansVersion=$revision_orleans_version" \
    "-p:VersionSuffix=$version_suffix" 2>&1)" || STATUS=$?
}

# Runs the revision validation for the given versioning properties.
# Arguments: OrleansVersion, PackageRevision, PackageRevisionOrleansVersion.
run_validation() {
  local orleans_version="$1"
  local revision="$2"
  local revision_orleans_version="$3"
  STATUS=0
  OUT="$(dotnet msbuild "$PROJECT" "$MSBUILD_NO_LOGO" "-t:$VALIDATE_TARGET" \
    "-p:OrleansVersion=$orleans_version" \
    "-p:PackageRevision=$revision" \
    "-p:PackageRevisionOrleansVersion=$revision_orleans_version" 2>&1)" || STATUS=$?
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

expect_failure() {
  [[ "$STATUS" -ne 0 ]] || fail "expected a non-zero exit status"
}

expect_version() {
  local expected="$1"
  expect_status 0
  [[ "$OUT" == "$expected" ]] || fail "expected version $expected"
}

expect_output() {
  local expected="$1"
  grep -qF -- "$expected" <<< "$OUT" || fail "expected output to contain: $expected"
}

run_test() {
  local name="$1" rc=0
  # Not inside an `if`: errexit is ignored in conditions, and the first failed
  # assertion must stop the test.
  set +e
  ( set -e; "$name" )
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

# --- Version -----------------------------------------------------------------

given_no_revision_when_evaluating_then_version_is_orleans_version() {
  run_version "$ORLEANS_VERSION" "" ""
  expect_version "$ORLEANS_VERSION"
}

given_revision_for_current_orleans_version_when_evaluating_then_revision_is_appended() {
  run_version "$ORLEANS_VERSION" "1" "$ORLEANS_VERSION"
  expect_version "$ORLEANS_VERSION.1"
}

given_revision_for_previous_orleans_version_when_evaluating_then_revision_is_dropped() {
  run_version "$NEXT_ORLEANS_VERSION" "1" "$ORLEANS_VERSION"
  expect_version "$NEXT_ORLEANS_VERSION"
}

given_orleans_version_of_revision_without_revision_when_evaluating_then_version_is_orleans_version() {
  run_version "$ORLEANS_VERSION" "" "$ORLEANS_VERSION"
  expect_version "$ORLEANS_VERSION"
}

# --- Prerelease suffix -------------------------------------------------------

given_suffix_when_evaluating_then_suffix_is_appended() {
  run_version "$ORLEANS_VERSION" "" "" "$VERSION_SUFFIX"
  expect_version "$ORLEANS_VERSION-$VERSION_SUFFIX"
}

given_revision_and_suffix_when_evaluating_then_suffix_follows_revision() {
  run_version "$ORLEANS_VERSION" "1" "$ORLEANS_VERSION" "$VERSION_SUFFIX"
  expect_version "$ORLEANS_VERSION.1-$VERSION_SUFFIX"
}

given_revision_for_previous_orleans_version_and_suffix_when_evaluating_then_only_suffix_is_appended() {
  run_version "$NEXT_ORLEANS_VERSION" "1" "$ORLEANS_VERSION" "$VERSION_SUFFIX"
  expect_version "$NEXT_ORLEANS_VERSION-$VERSION_SUFFIX"
}

# --- Validation --------------------------------------------------------------

given_revision_without_its_orleans_version_when_validating_then_fails() {
  run_validation "$ORLEANS_VERSION" "1" ""
  expect_failure
  expect_output "PackageRevisionOrleansVersion"
}

given_revision_with_its_orleans_version_when_validating_then_succeeds() {
  run_validation "$ORLEANS_VERSION" "1" "$ORLEANS_VERSION"
  expect_status 0
}

given_revision_for_previous_orleans_version_when_validating_then_succeeds() {
  run_validation "$NEXT_ORLEANS_VERSION" "1" "$ORLEANS_VERSION"
  expect_status 0
}

given_no_revision_when_validating_then_succeeds() {
  run_validation "$ORLEANS_VERSION" "" ""
  expect_status 0
}

# --- Committed files ---------------------------------------------------------

given_committed_props_when_evaluating_then_version_starts_with_orleans_version() {
  local orleans_version version
  STATUS=0
  OUT="$(dotnet msbuild "$PROJECT" "$MSBUILD_NO_LOGO" -getProperty:OrleansVersion 2>&1)" || STATUS=$?
  expect_status 0
  orleans_version="$OUT"
  OUT="$(dotnet msbuild "$PROJECT" "$MSBUILD_NO_LOGO" -getProperty:Version 2>&1)" || STATUS=$?
  expect_status 0
  version="$OUT"
  case "$version" in
    "$orleans_version" | "$orleans_version".*) ;;
    *) fail "expected version $version to be $orleans_version or a revision of it" ;;
  esac
}

# The prerelease suffix comes from the release tag (release.yml), never from the
# committed files, so main always builds a stable version.
given_committed_props_when_evaluating_then_version_has_no_suffix() {
  STATUS=0
  OUT="$(dotnet msbuild "$PROJECT" "$MSBUILD_NO_LOGO" -getProperty:Version 2>&1)" || STATUS=$?
  expect_status 0
  [[ "$OUT" != *-* ]] || fail "expected a version without a prerelease suffix"
}

# Renovate bumps $(OrleansVersion) by replacing the old version string in
# Directory.Packages.props, and accepts any occurrence once the packages read the
# new version. A revision's Orleans version kept in that file would be bumped
# with it, and the revision would carry over to the new Orleans version.
given_packages_props_when_reading_then_revision_properties_are_not_there() {
  local property
  for property in PackageRevision PackageRevisionOrleansVersion; do
    OUT="$(grep -n "<$property>" "$PACKAGES_PROPS" || true)"
    [[ -z "$OUT" ]] || fail "expected $property outside Directory.Packages.props"
  done
}

tests=(
  given_no_revision_when_evaluating_then_version_is_orleans_version
  given_revision_for_current_orleans_version_when_evaluating_then_revision_is_appended
  given_revision_for_previous_orleans_version_when_evaluating_then_revision_is_dropped
  given_orleans_version_of_revision_without_revision_when_evaluating_then_version_is_orleans_version
  given_suffix_when_evaluating_then_suffix_is_appended
  given_revision_and_suffix_when_evaluating_then_suffix_follows_revision
  given_revision_for_previous_orleans_version_and_suffix_when_evaluating_then_only_suffix_is_appended
  given_revision_without_its_orleans_version_when_validating_then_fails
  given_revision_with_its_orleans_version_when_validating_then_succeeds
  given_revision_for_previous_orleans_version_when_validating_then_succeeds
  given_no_revision_when_validating_then_succeeds
  given_committed_props_when_evaluating_then_version_starts_with_orleans_version
  given_committed_props_when_evaluating_then_version_has_no_suffix
  given_packages_props_when_reading_then_revision_properties_are_not_there
)

for t in "${tests[@]}"; do
  run_test "$t"
done

echo
echo "$passed passed, $failed failed"
[[ "$failed" -eq 0 ]]
