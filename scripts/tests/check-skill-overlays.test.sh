#!/usr/bin/env bash
# Tests for scripts/check-skill-overlays.sh.
#
# Each test copies .agents/ and scripts/ into a fresh temporary root and runs the
# copied script there, so the working tree is never modified. No network access.
#
# Ported unchanged from escendit/orleans-streaming-nats
# (scripts/tests/check-skill-overlays.test.sh @ 79a853a), which ported it from
# escendit/platform @ 85096da. It follows the shell conventions in
# docs/agents/build.md -> Shell scripts.
#
# Usage: scripts/tests/check-skill-overlays.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

passed=0
failed=0
ROOT=""
OUT=""
STATUS=0
OVERLAYS=".agents/skill-overlays/dotnet-test"

# Creates a fresh copy of the repository's .agents/ and scripts/ in $ROOT.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  cp -R "$REPO_ROOT/.agents" "$ROOT/.agents"
  cp -R "$REPO_ROOT/scripts" "$ROOT/scripts"
}

# Runs the copied checker with the given arguments; captures output and status.
run_check() {
  STATUS=0
  OUT="$("$ROOT/scripts/check-skill-overlays.sh" "$@" 2>&1)" || STATUS=$?
}

# Replaces line $2 of overlay $1 (relative to the overlay directory) with $3.
replace_line() {
  local overlay="$1" pattern="$2" replacement="$3"
  local file="$ROOT/$OVERLAYS/$overlay"
  grep -q -- "$pattern" "$file" || fail "pattern '$pattern' not found in $overlay"
  sed "s|^$pattern.*|$replacement|" "$file" > "$file.tmp"
  mv "$file.tmp" "$file"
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

run_test() {
  local name="$1" rc=0
  # Not inside an `if`: errexit is ignored in conditions, and the first failed
  # assertion must stop the test.
  set +e
  ( set -e; setup; "$name" )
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

given_committed_overlays_when_checking_then_succeeds() {
  run_check
  expect_status 0
  expect_output "ok: $OVERLAYS/run-tests.md binds dotnet-test/run-tests"
  expect_output "ok: $OVERLAYS/scaffold-dotnet-test-project.md binds dotnet-test/scaffold-dotnet-test-project"
}

given_stale_binding_revision_when_checking_then_reports_mismatch() {
  replace_line run-tests.md 'binding-revision:' 'binding-revision: "0"'
  run_check
  expect_status 1
  expect_output "binding-revision mismatch"
}

given_core_for_another_skill_when_checking_then_reports_mismatch() {
  replace_line run-tests.md 'core:' 'core: dotnet-test/filter-syntax'
  run_check
  expect_status 1
  expect_output "core is 'dotnet-test/filter-syntax', expected 'dotnet-test/run-tests'"
}

given_unsupported_mode_when_checking_then_reports_mode() {
  replace_line run-tests.md 'mode:' 'mode: replace'
  run_check
  expect_status 1
  expect_output "mode is 'replace', expected 'extend'"
}

given_missing_frontmatter_field_when_checking_then_reports_missing_field() {
  replace_line run-tests.md 'mode:' ''
  run_check
  expect_status 1
  expect_output "mode is '', expected 'extend'"
}

given_overlay_for_unknown_skill_when_checking_then_reports_unknown_skill() {
  cp "$ROOT/$OVERLAYS/run-tests.md" "$ROOT/$OVERLAYS/no-such-skill.md"
  run_check
  expect_status 1
  expect_output "no-such-skill.md: dotnet-test has no skill no-such-skill"
}

given_skill_without_overlay_support_when_checking_then_reports_no_binding() {
  sed 's|^core:.*|core: dotnet-test/filter-syntax|' "$ROOT/$OVERLAYS/run-tests.md" \
    > "$ROOT/$OVERLAYS/filter-syntax.md"
  run_check
  expect_status 1
  expect_output "filter-syntax.md: skill dotnet-test/filter-syntax doesn't support overlays"
}

given_overlay_for_unknown_plugin_when_checking_then_reports_unknown_plugin() {
  mkdir -p "$ROOT/.agents/skill-overlays/no-such-plugin"
  cp "$ROOT/$OVERLAYS/run-tests.md" "$ROOT/.agents/skill-overlays/no-such-plugin/run-tests.md"
  run_check
  expect_status 1
  expect_output "no-such-plugin/run-tests.md: no vendored plugin no-such-plugin"
}

given_unknown_option_when_running_then_prints_usage() {
  run_check --bogus
  expect_status 2
  expect_output "Usage:"
}

given_overlay_outside_plugin_directory_when_checking_then_reports_misplaced_file() {
  cp "$ROOT/$OVERLAYS/run-tests.md" "$ROOT/.agents/skill-overlays/run-tests.md"
  run_check
  expect_status 1
  expect_output ".agents/skill-overlays/run-tests.md: not an overlay path"
}

given_overlay_in_nested_directory_when_checking_then_reports_misplaced_file() {
  mkdir -p "$ROOT/$OVERLAYS/nested"
  cp "$ROOT/$OVERLAYS/run-tests.md" "$ROOT/$OVERLAYS/nested/run-tests.md"
  run_check
  expect_status 1
  expect_output "$OVERLAYS/nested/run-tests.md: not an overlay path"
}

given_overlay_with_wrong_extension_when_checking_then_reports_misplaced_file() {
  mv "$ROOT/$OVERLAYS/run-tests.md" "$ROOT/$OVERLAYS/run-tests.MD"
  run_check
  expect_status 1
  expect_output "$OVERLAYS/run-tests.MD: not an overlay path"
}

tests=(
  given_committed_overlays_when_checking_then_succeeds
  given_stale_binding_revision_when_checking_then_reports_mismatch
  given_core_for_another_skill_when_checking_then_reports_mismatch
  given_unsupported_mode_when_checking_then_reports_mode
  given_missing_frontmatter_field_when_checking_then_reports_missing_field
  given_overlay_for_unknown_skill_when_checking_then_reports_unknown_skill
  given_skill_without_overlay_support_when_checking_then_reports_no_binding
  given_overlay_for_unknown_plugin_when_checking_then_reports_unknown_plugin
  given_unknown_option_when_running_then_prints_usage
  given_overlay_outside_plugin_directory_when_checking_then_reports_misplaced_file
  given_overlay_in_nested_directory_when_checking_then_reports_misplaced_file
  given_overlay_with_wrong_extension_when_checking_then_reports_misplaced_file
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
