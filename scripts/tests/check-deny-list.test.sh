#!/usr/bin/env bash
# Tests for scripts/check-deny-list.sh.
#
# Each test builds a fresh temporary git repository with a copy of the checker
# and runs the copy there, so the working tree is never modified. The deny-list
# is scripts/tests/fixtures/deny-list.txt, whose terms are made up. No network
# access.
#
# Test names and helpers follow the shell conventions in docs/agents/build.md.
#
# Requires: bash, git.
#
# Usage: scripts/tests/check-deny-list.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

readonly FIXTURE="$REPO_ROOT/scripts/tests/fixtures/deny-list.txt"
# Terms from the fixture, and a neutral text with none of them.
readonly HOST_TERM="db.forbidden.invalid"
readonly ORG_TERM="Org-Forbidden"
readonly NEUTRAL="The organization org-01 places com.example.sales.order.placed.v1."
readonly DENY_LISTED="deny-listed term"

passed=0
failed=0
ROOT=""
OUT=""
STATUS=0

# Creates a fresh git repository with a copy of the checker in $ROOT/scripts/,
# committed, so that the checker's own file is tracked like in the repository.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  mkdir -p "$ROOT/scripts"
  cp "$REPO_ROOT/scripts/check-deny-list.sh" "$ROOT/scripts/"
  git -C "$ROOT" init -q -b main
  git -C "$ROOT" config user.name "Test"
  git -C "$ROOT" config user.email "test@example.com"
  git -C "$ROOT" config commit.gpgsign false
  git -C "$ROOT" add -A
  git -C "$ROOT" commit -q -m "chore: initial commit"
}

# Writes text $2 to file $1 (relative to $ROOT) and stages it.
tracked_file() {
  local path="$1" text="$2"
  mkdir -p "$(dirname "$ROOT/$path")"
  printf '%s\n' "$text" > "$ROOT/$path"
  git -C "$ROOT" add -- "$path"
}

# Commits everything staged with message $1.
commit() {
  local message="$1"
  git -C "$ROOT" commit -q --allow-empty -m "$message"
}

# Runs the copied checker with the given arguments; captures output and status.
run_check() {
  STATUS=0
  OUT="$("$ROOT/scripts/check-deny-list.sh" "$@" 2>&1)" || STATUS=$?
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
  if grep -qiF -- "$unexpected" <<< "$OUT"; then
    fail "expected output not to contain: $unexpected"
  fi
}

# The output is public in CI: it may name where a term is, never the term.
expect_no_term_in_output() {
  expect_no_output "$HOST_TERM"
  expect_no_output "$ORG_TERM"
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

given_neutral_files_when_checking_then_succeeds() {
  tracked_file docs/example.md "$NEUTRAL"
  run_check --list "$FIXTURE"
  expect_status 0
  expect_output "ok: no deny-listed term found (2 terms checked)"
}

given_term_in_file_content_when_checking_then_fails_with_the_location_only() {
  tracked_file docs/example.md "$NEUTRAL"$'\n'"Host=$HOST_TERM;Port=5432"
  run_check --list "$FIXTURE"
  expect_status 1
  expect_output "error: docs/example.md:2: contains a $DENY_LISTED"
  expect_output "1 $DENY_LISTED(s) found"
  expect_no_term_in_output
  expect_no_output "Port=5432"
}

given_term_in_different_case_when_checking_then_fails() {
  tracked_file src/Example.cs "// ${ORG_TERM^^}"
  run_check --list "$FIXTURE"
  expect_status 1
  expect_output "error: src/Example.cs:1: contains a $DENY_LISTED"
  expect_no_term_in_output
}

given_terms_in_several_files_when_checking_then_reports_each_location() {
  tracked_file a.md "$HOST_TERM"
  tracked_file b/c.md "$NEUTRAL"$'\n'"$NEUTRAL"$'\n'"$ORG_TERM"
  run_check --list "$FIXTURE"
  expect_status 1
  expect_output "error: a.md:1:"
  expect_output "error: b/c.md:3:"
  expect_output "2 $DENY_LISTED(s) found"
}

given_term_in_untracked_file_when_checking_then_ignores_it() {
  printf '%s\n' "$HOST_TERM" > "$ROOT/untracked.md"
  run_check --list "$FIXTURE"
  expect_status 0
}

given_term_in_tracked_file_path_when_checking_then_fails() {
  tracked_file "deploy/$ORG_TERM/values.yaml" "$NEUTRAL"
  run_check --list "$FIXTURE"
  expect_status 1
  expect_output "error: deploy/[redacted]/values.yaml: its path contains a $DENY_LISTED"
  expect_no_term_in_output
}

given_term_in_content_of_file_whose_path_has_a_term_when_checking_then_redacts_the_path() {
  tracked_file "${HOST_TERM}/${ORG_TERM,,}-${HOST_TERM^^}.md" "$ORG_TERM"
  run_check --list "$FIXTURE"
  expect_status 1
  expect_output "error: [redacted]/[redacted]-[redacted].md:1: contains a $DENY_LISTED"
  expect_output "error: [redacted]/[redacted]-[redacted].md: its path contains a $DENY_LISTED"
  expect_output "2 $DENY_LISTED(s) found"
  expect_no_term_in_output
}

given_term_in_binary_file_when_checking_then_ignores_it() {
  printf '%s\0binary\n' "$HOST_TERM" > "$ROOT/image.bin"
  git -C "$ROOT" add image.bin
  run_check --list "$FIXTURE"
  expect_status 0
}

given_term_in_commit_message_in_range_when_checking_then_fails_with_the_commit_only() {
  commit "docs: describe the setup at $HOST_TERM"
  local sha
  sha="$(git -C "$ROOT" rev-parse HEAD)"
  run_check --list "$FIXTURE" --range "main~1..main"
  expect_status 1
  expect_output "error: commit ${sha:0:12}: its message contains a $DENY_LISTED"
  expect_no_term_in_output
}

given_term_in_commit_message_body_when_checking_then_fails() {
  commit "docs: add an example"$'\n\n'"Asked for by $ORG_TERM."
  run_check --list "$FIXTURE" --range "main~1..main"
  expect_status 1
  expect_output "its message contains a $DENY_LISTED"
}

given_term_in_commit_message_outside_range_when_checking_then_succeeds() {
  commit "docs: describe the setup at $HOST_TERM"
  commit "docs: add an example"
  run_check --list "$FIXTURE" --range "main~1..main"
  expect_status 0
}

given_term_in_commit_message_without_range_when_checking_then_succeeds() {
  commit "docs: describe the setup at $HOST_TERM"
  run_check --list "$FIXTURE"
  expect_status 0
}

given_invalid_range_when_checking_then_fails_with_usage_error() {
  run_check --list "$FIXTURE" --range "no-such-ref..main"
  expect_status 2
  expect_output "error: not a valid revision range"
}

given_list_in_environment_when_checking_then_uses_it() {
  tracked_file a.md "$NEUTRAL"$'\n'"contact: ops.example-only"
  STATUS=0
  OUT="$(DENY_LIST=$'# comment\nops.example-only' "$ROOT/scripts/check-deny-list.sh" 2>&1)" || STATUS=$?
  expect_status 1
  expect_output "error: a.md:2: contains a $DENY_LISTED"
  expect_no_output "ops.example-only"
}

given_list_with_crlf_and_surrounding_whitespace_when_checking_then_trims_the_terms() {
  local list="$WORK/crlf-list.txt"
  printf '  %s  \r\n\r\n   \r\n' "$HOST_TERM" > "$list"
  tracked_file a.md "url: https://$HOST_TERM/"
  run_check --list "$list"
  expect_status 1
  expect_output "error: a.md:1: contains a $DENY_LISTED"
  expect_output "1 $DENY_LISTED(s) found"
}

given_list_of_only_blank_lines_and_comments_when_checking_then_fails() {
  # An empty pattern would match every line; a list with no term must not pass.
  local list="$WORK/empty-list.txt"
  printf '# only a comment\n\n   \n' > "$list"
  tracked_file a.md "$NEUTRAL"
  run_check --list "$list"
  expect_status 1
  expect_output "error: the deny-list is empty"
}

given_no_list_when_checking_then_fails() {
  STATUS=0
  OUT="$(env -u DENY_LIST "$ROOT/scripts/check-deny-list.sh" 2>&1)" || STATUS=$?
  expect_status 1
  expect_output "error: the deny-list is empty"
}

given_missing_list_file_when_checking_then_fails_with_usage_error() {
  run_check --list "$WORK/no-such-file.txt"
  expect_status 2
  expect_output "error: no such file"
}

given_unknown_option_when_running_then_prints_usage() {
  run_check --bogus
  expect_status 2
  expect_output "Usage:"
}

given_help_option_when_running_then_prints_usage() {
  run_check --help
  expect_status 0
  expect_output "Usage:"
}

given_this_repository_when_checking_with_the_fixture_then_succeeds_except_for_the_fixture_tests() {
  # The fixture terms appear only in the fixture and in this test file.
  STATUS=0
  OUT="$("$REPO_ROOT/scripts/check-deny-list.sh" --list "$FIXTURE" 2>&1)" || STATUS=$?
  expect_status 1
  local unexpected
  unexpected="$(grep '^error: ' <<< "$OUT" \
    | grep -v -e '^error: scripts/tests/fixtures/deny-list.txt:' -e '^error: scripts/tests/check-deny-list.test.sh:' \
    || true)"
  [[ -z "$unexpected" ]] || fail "unexpected matches: $unexpected"
}

tests=(
  given_neutral_files_when_checking_then_succeeds
  given_term_in_file_content_when_checking_then_fails_with_the_location_only
  given_term_in_different_case_when_checking_then_fails
  given_terms_in_several_files_when_checking_then_reports_each_location
  given_term_in_untracked_file_when_checking_then_ignores_it
  given_term_in_tracked_file_path_when_checking_then_fails
  given_term_in_content_of_file_whose_path_has_a_term_when_checking_then_redacts_the_path
  given_term_in_binary_file_when_checking_then_ignores_it
  given_term_in_commit_message_in_range_when_checking_then_fails_with_the_commit_only
  given_term_in_commit_message_body_when_checking_then_fails
  given_term_in_commit_message_outside_range_when_checking_then_succeeds
  given_term_in_commit_message_without_range_when_checking_then_succeeds
  given_invalid_range_when_checking_then_fails_with_usage_error
  given_list_in_environment_when_checking_then_uses_it
  given_list_with_crlf_and_surrounding_whitespace_when_checking_then_trims_the_terms
  given_list_of_only_blank_lines_and_comments_when_checking_then_fails
  given_no_list_when_checking_then_fails
  given_missing_list_file_when_checking_then_fails_with_usage_error
  given_unknown_option_when_running_then_prints_usage
  given_help_option_when_running_then_prints_usage
  given_this_repository_when_checking_with_the_fixture_then_succeeds_except_for_the_fixture_tests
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
