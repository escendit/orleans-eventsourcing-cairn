#!/usr/bin/env bash
# Tests for scripts/check-agents-md-size.sh.
#
# Each test builds a fresh temporary root with a copy of the checker and the
# AGENTS.md files it needs, and runs the copy there, so the working tree is never
# modified. No network access.
#
# Test names and helpers follow the shell conventions in docs/agents/build.md.
#
# Usage: scripts/tests/check-agents-md-size.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

readonly LIMIT=32768
readonly AGENTS_MD="AGENTS.md"

passed=0
failed=0
ROOT=""
OUT=""
STATUS=0

# Creates a fresh root with a copy of the checker in $ROOT/scripts/.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  mkdir -p "$ROOT/scripts"
  cp "$REPO_ROOT/scripts/check-agents-md-size.sh" "$ROOT/scripts/"
}

# Writes an AGENTS.md of exactly $2 bytes in directory $1 (relative to $ROOT).
agents_md() {
  local dir="$1" bytes="$2"
  mkdir -p "$ROOT/$dir"
  head -c "$bytes" /dev/zero | tr '\0' 'a' > "$ROOT/$dir/$AGENTS_MD"
}

# Runs the copied checker with the given arguments; captures output and status.
run_check() {
  STATUS=0
  OUT="$("$ROOT/scripts/check-agents-md-size.sh" "$@" 2>&1)" || STATUS=$?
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

expect_no_output() {
  local unexpected="$1"
  if grep -qF -- "$unexpected" <<< "$OUT"; then
    fail "expected output not to contain: $unexpected"
  fi
}

run_test() {
  local name="$1" rc=0
  setup
  # Not inside an `if`: errexit is ignored in conditions, and the first failed
  # assertion must stop the test.
  set +e
  (
    set -e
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

# --- Tests -------------------------------------------------------------------

given_small_root_agents_md_when_checking_then_succeeds() {
  agents_md . 1000
  run_check
  expect_status 0
  expect_output "ok: AGENTS.md (1000 bytes)"
}

given_root_agents_md_of_exactly_the_limit_when_checking_then_succeeds() {
  agents_md . "$LIMIT"
  run_check
  expect_status 0
  expect_output "($LIMIT bytes)"
}

given_root_agents_md_over_the_limit_when_checking_then_fails() {
  agents_md . $((LIMIT + 1))
  run_check
  expect_status 1
  expect_output "error: AGENTS.md: $((LIMIT + 1)) bytes, over the limit of $LIMIT"
}

given_nested_chain_within_the_limit_when_checking_then_succeeds() {
  agents_md . 20000
  agents_md tests 12768
  run_check
  expect_status 0
  expect_output "ok: AGENTS.md + tests/AGENTS.md ($LIMIT bytes)"
}

given_nested_chain_over_the_limit_when_checking_then_fails_and_names_each_file() {
  agents_md . 20000
  agents_md tests 12769
  run_check
  expect_status 1
  expect_output "error: AGENTS.md + tests/AGENTS.md: $((LIMIT + 1)) bytes, over the limit of $LIMIT"
  expect_output "  20000 AGENTS.md"
  expect_output "  12769 tests/AGENTS.md"
}

given_directory_between_nested_files_without_agents_md_when_checking_then_counts_the_whole_chain() {
  agents_md . 20000
  agents_md tests 10000
  agents_md tests/Orleans/Project.Tests 3000
  run_check
  expect_status 1
  expect_output "error: AGENTS.md + tests/AGENTS.md + tests/Orleans/Project.Tests/AGENTS.md: 33000 bytes"
}

given_sibling_nested_files_each_within_the_limit_when_checking_then_succeeds() {
  # Siblings are never loaded together, so only each chain counts.
  agents_md . 20000
  agents_md src 12000
  agents_md tests 12000
  run_check
  expect_status 0
  expect_output "ok: AGENTS.md + src/AGENTS.md (32000 bytes)"
  expect_output "ok: AGENTS.md + tests/AGENTS.md (32000 bytes)"
}

given_nested_file_without_root_agents_md_when_checking_then_fails() {
  agents_md tests 100
  run_check
  expect_status 1
  expect_output "error: no AGENTS.md at the repository root"
}

given_agents_md_inside_git_directory_when_checking_then_ignores_it() {
  agents_md . 1000
  agents_md .git/hooks $((LIMIT + 1))
  run_check
  expect_status 0
  expect_no_output ".git"
}

given_symlinked_claude_md_when_checking_then_counts_agents_md_once() {
  agents_md . 20000
  ln -s "$AGENTS_MD" "$ROOT/CLAUDE.md"
  run_check
  expect_status 0
  expect_output "ok: AGENTS.md (20000 bytes)"
}

given_unknown_option_when_running_then_prints_usage() {
  agents_md . 1000
  run_check --bogus
  expect_status 2
  expect_output "Usage:"
}

given_help_option_when_running_then_prints_usage() {
  run_check --help
  expect_status 0
  expect_output "Usage:"
}

given_this_repository_when_checking_then_succeeds() {
  STATUS=0
  OUT="$("$REPO_ROOT/scripts/check-agents-md-size.sh" 2>&1)" || STATUS=$?
  expect_status 0
  expect_output "ok: AGENTS.md"
}

tests=(
  given_small_root_agents_md_when_checking_then_succeeds
  given_root_agents_md_of_exactly_the_limit_when_checking_then_succeeds
  given_root_agents_md_over_the_limit_when_checking_then_fails
  given_nested_chain_within_the_limit_when_checking_then_succeeds
  given_nested_chain_over_the_limit_when_checking_then_fails_and_names_each_file
  given_directory_between_nested_files_without_agents_md_when_checking_then_counts_the_whole_chain
  given_sibling_nested_files_each_within_the_limit_when_checking_then_succeeds
  given_nested_file_without_root_agents_md_when_checking_then_fails
  given_agents_md_inside_git_directory_when_checking_then_ignores_it
  given_symlinked_claude_md_when_checking_then_counts_agents_md_once
  given_unknown_option_when_running_then_prints_usage
  given_help_option_when_running_then_prints_usage
  given_this_repository_when_checking_then_succeeds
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
