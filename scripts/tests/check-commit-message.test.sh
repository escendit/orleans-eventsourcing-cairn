#!/usr/bin/env bash
# Tests for scripts/check-commit-message.sh.
#
# Ported from escendit/platform (scripts/tests/check-commit-message.test.sh @
# 85096da). Scopes are free-form here, so the scope list tests are replaced by
# scope format tests.
#
# The checker is pure text processing: no network, no git repository, and the
# working tree is never modified. Message files are written to a temporary
# directory that is removed on exit.
#
# Usage: scripts/tests/check-commit-message.test.sh
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
CHECK="$REPO_ROOT/scripts/check-commit-message.sh"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

passed=0
failed=0
OUT=""
STATUS=0

# Runs the checker with the given arguments; captures output and status.
run_check() {
  STATUS=0
  OUT="$("$CHECK" "$@" 2>&1)" || STATUS=$?
}

# Writes stdin to a fresh message file and prints its path.
message_file() {
  local file
  file="$(mktemp "$WORK/msg.XXXXXX")"
  cat > "$file"
  echo "$file"
}

# Checks a single header the way a PR title is checked.
run_title() {
  local title="$1"
  run_check --title "$title"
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

# --- Valid headers -----------------------------------------------------------

given_type_and_summary_when_checking_then_succeeds() {
  run_title "feat: add subject builder"
  expect_status 0
}

given_type_scope_and_summary_when_checking_then_succeeds() {
  run_title "feat(streaming): add JetStream queue adapter"
  expect_status 0
}

given_breaking_change_marker_when_checking_then_succeeds() {
  run_title "fix(subjects)!: use CloudEvents id as Nats-Msg-Id"
  expect_status 0
}

given_breaking_change_marker_without_scope_when_checking_then_succeeds() {
  run_title "refactor!: drop the legacy envelope"
  expect_status 0
}

given_every_allowed_type_when_checking_then_succeeds() {
  local type
  for type in feat fix refactor perf style test docs build ci chore revert; do
    run_title "$type: change something"
    expect_status 0
  done
}

given_header_of_exactly_72_characters_when_checking_then_succeeds() {
  local header="docs: "
  while [[ "${#header}" -lt 72 ]]; do header+="x"; done
  run_title "$header"
  expect_status 0
}

given_message_file_with_body_footers_and_comments_when_checking_then_checks_only_the_header() {
  local file
  file="$(message_file <<'EOF'
# Please enter the commit message for your changes.

chore(deps): bump NATS.Net to 2.6.0

The new client fixes a reconnect race. Body lines can be Anything.

Refs #14
Co-Authored-By: Someone <someone@example.com>
# On branch feature/x
# ------------------------ >8 ------------------------
# Do not modify or remove the line above.
diff --git a/README.md b/README.md
EOF
)"
  run_check "$file"
  expect_status 0
}

# --- Scopes (free-form, one lower-case kebab-case scope) ---------------------

given_arbitrary_lower_case_scope_when_checking_then_succeeds() {
  local scope
  for scope in billing streaming subject-builder deps deps-dev nats2 a; do
    run_title "feat($scope): change something"
    expect_status 0
  done
}

given_empty_scope_when_checking_then_fails() {
  run_title "feat(): add subject builder"
  expect_status 1
  expect_output "empty scope"
}

given_upper_case_scope_when_checking_then_fails() {
  local scope
  for scope in Streaming NuGet DEPS; do
    run_title "feat($scope): change something"
    expect_status 1
    expect_output "invalid scope '$scope'"
  done
}

given_multiple_scopes_when_checking_then_fails() {
  local scope
  for scope in "a,b" "a, b" "a b" "a/b" "a.b" "a_b"; do
    run_title "feat($scope): change something"
    expect_status 1
    expect_output "invalid scope '$scope'"
  done
}

given_scope_with_leading_or_trailing_or_double_hyphen_when_checking_then_fails() {
  local scope
  for scope in "-x" "x-" "a--b"; do
    run_title "feat($scope): change something"
    expect_status 1
    expect_output "invalid scope '$scope'"
  done
}

given_scope_starting_with_digit_when_checking_then_fails() {
  run_title "feat(2fa): change something"
  expect_status 1
  expect_output "invalid scope '2fa'"
}

given_scope_with_surrounding_whitespace_when_checking_then_fails() {
  local scope
  for scope in " deps" "deps "; do
    run_title "feat($scope): change something"
    expect_status 1
    expect_output "invalid scope"
  done
}

given_non_ascii_lower_case_scope_when_checking_then_fails() {
  local scope
  for scope in "é" "straße"; do
    run_title "feat($scope): change something"
    expect_status 1
    expect_output "invalid scope '$scope'"
  done
}

given_nested_parentheses_when_checking_then_fails() {
  run_title "feat((x)): change something"
  expect_status 1
}

given_invalid_scope_when_checking_then_explains_the_scope_format() {
  run_title "feat(Streaming): change something"
  expect_status 1
  expect_output "lower-case"
}

# --- Invalid headers ---------------------------------------------------------

given_header_without_type_when_checking_then_fails() {
  run_title "Add subject builder"
  expect_status 1
  expect_output "not a Conventional Commits header"
}

given_unknown_type_when_checking_then_fails_and_lists_allowed_types() {
  run_title "feature: add subject builder"
  expect_status 1
  expect_output "unknown type 'feature'"
  expect_output "feat, fix, refactor"
}

given_uppercase_type_when_checking_then_fails() {
  run_title "Feat: add subject builder"
  expect_status 1
  expect_output "unknown type 'Feat'"
}

given_legacy_review_and_qa_prefixes_when_checking_then_fail() {
  local type
  for type in review qa; do
    run_title "$type: spell out the non-breaking space"
    expect_status 1
    expect_output "unknown type '$type'"
  done
}

given_summary_starting_uppercase_when_checking_then_fails() {
  run_title "feat: Add subject builder"
  expect_status 1
  expect_output "must start with a lower-case letter"
}

given_summary_with_trailing_period_when_checking_then_fails() {
  run_title "feat: add subject builder."
  expect_status 1
  expect_output "must not end with a period"
}

given_no_space_after_colon_when_checking_then_fails() {
  run_title "feat:add subject builder"
  expect_status 1
  expect_output "not a Conventional Commits header"
}

given_two_spaces_after_colon_when_checking_then_fails() {
  run_title "feat:  add subject builder"
  expect_status 1
  expect_output "must start with a lower-case letter"
}

given_trailing_whitespace_when_checking_then_fails() {
  run_title "feat: add subject builder "
  expect_status 1
  expect_output "trailing whitespace"
}

given_empty_summary_when_checking_then_fails() {
  run_title "feat: "
  expect_status 1
}

given_header_of_73_characters_when_checking_then_fails() {
  local header="docs: "
  while [[ "${#header}" -lt 73 ]]; do header+="x"; done
  run_title "$header"
  expect_status 1
  expect_output "73 characters"
}

given_empty_title_when_checking_then_fails() {
  run_title ""
  expect_status 1
  expect_output "empty"
}

given_message_file_with_only_comments_when_checking_then_fails() {
  local file
  file="$(message_file <<'EOF'
# Please enter the commit message for your changes.

# On branch feature/x
EOF
)"
  run_check "$file"
  expect_status 1
  expect_output "empty"
}

given_git_default_revert_message_when_checking_then_fails() {
  run_title 'Revert "feat: add subject builder"'
  expect_status 1
}

# --- Autosquash commits ------------------------------------------------------

given_fixup_commit_when_checking_locally_then_succeeds() {
  local file
  file="$(message_file <<< "fixup! feat: add subject builder")"
  run_check "$file"
  expect_status 0
}

given_fixup_commit_when_checking_strictly_then_fails() {
  local file
  file="$(message_file <<< "fixup! feat: add subject builder")"
  run_check --strict "$file"
  expect_status 1
  expect_output "autosquash"
}

given_squash_and_amend_commits_when_checking_strictly_then_fails() {
  local prefix
  for prefix in "squash!" "amend!"; do
    run_check --strict --title "$prefix feat: add subject builder"
    expect_status 1
    expect_output "autosquash"
  done
}

given_valid_header_when_checking_strictly_then_succeeds() {
  run_check --strict --title "ci: check pull request titles"
  expect_status 0
}

# --- --no-length-limit (CI passes it only for Renovate) ----------------------

# Renovate titles that are valid Conventional Commits but longer than 72.
RENOVATE_TITLE="chore(deps): update dependency microsoft.extensions.ai.abstractions to v9.10.0"
RENOVATE_DIGEST_TITLE="chore(deps): update mcr.microsoft.com/dotnet/aspnet:9.0 docker digest to 1a2b3c4"
# The shape Renovate builds from a groupName in the escendit/.github preset.
RENOVATE_GROUP_TITLE="chore(deps): update NuGet: Microsoft.Extensions update to v10.1.0 (minor)"

given_header_over_72_characters_when_checking_with_no_length_limit_then_succeeds() {
  run_check --strict --no-length-limit --title "$RENOVATE_TITLE"
  expect_status 0
}

given_renovate_digest_title_when_checking_with_no_length_limit_then_succeeds() {
  run_check --strict --no-length-limit --title "$RENOVATE_DIGEST_TITLE"
  expect_status 0
}

given_org_preset_group_title_when_checking_with_no_length_limit_then_succeeds() {
  [[ "${#RENOVATE_GROUP_TITLE}" -gt 72 ]] || fail "the group title is not over 72 characters"
  run_check --strict --no-length-limit --title "$RENOVATE_GROUP_TITLE"
  expect_status 0
}

given_header_over_72_characters_when_checking_without_no_length_limit_then_fails() {
  run_check --strict --title "$RENOVATE_TITLE"
  expect_status 1
  expect_output "${#RENOVATE_TITLE} characters"
}

given_invalid_long_header_when_checking_with_no_length_limit_then_still_fails() {
  local tail="update dependency microsoft.extensions.ai.abstractions to v9.10.0"
  local headers=(
    "feature(deps): $tail"
    "chore(NuGet): $tail"
    "chore(deps): Update dependency microsoft.extensions.ai.abstractions to v9.10.0"
    "chore(deps): $tail."
    "chore(deps): $tail "
    "chore(deps) $tail"
  )
  local reasons=(
    "unknown type"
    "invalid scope"
    "lower-case"
    "period"
    "trailing whitespace"
    "not a Conventional Commits header"
  )
  local i
  for i in "${!headers[@]}"; do
    [[ "${#headers[$i]}" -gt 72 ]] || fail "test header $i is not over 72 characters"
    run_check --strict --no-length-limit --title "${headers[$i]}"
    expect_status 1
    expect_output "${reasons[$i]}"
  done
}

given_fixup_commit_when_checking_strictly_with_no_length_limit_then_fails() {
  run_check --strict --no-length-limit --title "fixup! $RENOVATE_TITLE"
  expect_status 1
  expect_output "autosquash"
}

given_message_file_with_long_header_when_checking_with_no_length_limit_then_succeeds() {
  local file
  file="$(message_file <<EOF
$RENOVATE_TITLE

This PR contains the following updates.
EOF
)"
  run_check --strict --no-length-limit "$file"
  expect_status 0
}

given_no_length_limit_before_strict_when_checking_then_succeeds() {
  run_check --no-length-limit --strict --title "$RENOVATE_TITLE"
  expect_status 0
}

# --- Usage -------------------------------------------------------------------

given_no_arguments_when_running_then_prints_usage() {
  run_check
  expect_status 2
  expect_output "Usage:"
}

given_unknown_option_when_running_then_prints_usage() {
  run_check --bogus
  expect_status 2
  expect_output "Usage:"
}

given_title_without_value_when_running_then_prints_usage() {
  run_check --title
  expect_status 2
  expect_output "Usage:"
}

given_missing_message_file_when_running_then_fails_with_usage_error() {
  run_check "$WORK/does-not-exist"
  expect_status 2
  expect_output "not found"
}

given_list_option_when_running_then_prints_only_types() {
  run_check --list
  expect_status 0
  expect_output "type feat"
  expect_output "type revert"
  expect_no_output "scope"
}

# --- Drift guard -------------------------------------------------------------

readonly GUIDE="docs/agents/git.md"
readonly GUIDE_SECTION="## Commit messages"

# Prints the first-column backticked values of the Markdown table whose header
# row starts with "| $1 |" inside $GUIDE -> $GUIDE_SECTION. Tables may be
# indented under a list item.
guide_table_values() {
  local column="$1"
  awk -v header="| $column |" -v section="$GUIDE_SECTION" '
    /^## / { in_section = ($0 == section) }
    !in_section { next }
    { line = $0; sub(/^[ \t]+/, "", line) }
    index(line, header) == 1 { in_table = 1; next }
    in_table && line !~ /^\|/ { in_table = 0 }
    in_table && match(line, /^\| `[^`]+`/) { print substr(line, 4, RLENGTH - 4) }
  ' "$REPO_ROOT/$GUIDE"
}

given_git_guide_when_listing_types_then_matches_the_checker() {
  local documented checked
  documented="$(guide_table_values Type)"
  run_check --list
  expect_status 0
  checked="$(sed -n 's/^type //p' <<< "$OUT")"
  [[ -n "$documented" ]] || fail "no type table found in $GUIDE -> $GUIDE_SECTION"
  [[ "$documented" == "$checked" ]] \
    || fail "$GUIDE types [${documented//$'\n'/ }] differ from the checker [${checked//$'\n'/ }]"
}

tests=(
  given_type_and_summary_when_checking_then_succeeds
  given_type_scope_and_summary_when_checking_then_succeeds
  given_breaking_change_marker_when_checking_then_succeeds
  given_breaking_change_marker_without_scope_when_checking_then_succeeds
  given_every_allowed_type_when_checking_then_succeeds
  given_header_of_exactly_72_characters_when_checking_then_succeeds
  given_message_file_with_body_footers_and_comments_when_checking_then_checks_only_the_header
  given_arbitrary_lower_case_scope_when_checking_then_succeeds
  given_empty_scope_when_checking_then_fails
  given_upper_case_scope_when_checking_then_fails
  given_multiple_scopes_when_checking_then_fails
  given_scope_with_leading_or_trailing_or_double_hyphen_when_checking_then_fails
  given_scope_starting_with_digit_when_checking_then_fails
  given_scope_with_surrounding_whitespace_when_checking_then_fails
  given_non_ascii_lower_case_scope_when_checking_then_fails
  given_nested_parentheses_when_checking_then_fails
  given_invalid_scope_when_checking_then_explains_the_scope_format
  given_header_without_type_when_checking_then_fails
  given_unknown_type_when_checking_then_fails_and_lists_allowed_types
  given_uppercase_type_when_checking_then_fails
  given_legacy_review_and_qa_prefixes_when_checking_then_fail
  given_summary_starting_uppercase_when_checking_then_fails
  given_summary_with_trailing_period_when_checking_then_fails
  given_no_space_after_colon_when_checking_then_fails
  given_two_spaces_after_colon_when_checking_then_fails
  given_trailing_whitespace_when_checking_then_fails
  given_empty_summary_when_checking_then_fails
  given_header_of_73_characters_when_checking_then_fails
  given_empty_title_when_checking_then_fails
  given_message_file_with_only_comments_when_checking_then_fails
  given_git_default_revert_message_when_checking_then_fails
  given_fixup_commit_when_checking_locally_then_succeeds
  given_fixup_commit_when_checking_strictly_then_fails
  given_squash_and_amend_commits_when_checking_strictly_then_fails
  given_valid_header_when_checking_strictly_then_succeeds
  given_header_over_72_characters_when_checking_with_no_length_limit_then_succeeds
  given_renovate_digest_title_when_checking_with_no_length_limit_then_succeeds
  given_org_preset_group_title_when_checking_with_no_length_limit_then_succeeds
  given_header_over_72_characters_when_checking_without_no_length_limit_then_fails
  given_invalid_long_header_when_checking_with_no_length_limit_then_still_fails
  given_fixup_commit_when_checking_strictly_with_no_length_limit_then_fails
  given_message_file_with_long_header_when_checking_with_no_length_limit_then_succeeds
  given_no_length_limit_before_strict_when_checking_then_succeeds
  given_no_arguments_when_running_then_prints_usage
  given_unknown_option_when_running_then_prints_usage
  given_title_without_value_when_running_then_prints_usage
  given_missing_message_file_when_running_then_fails_with_usage_error
  given_list_option_when_running_then_prints_only_types
  given_git_guide_when_listing_types_then_matches_the_checker
)

for t in "${tests[@]}"; do
  run_test "$t"
done

echo
echo "$passed passed, $failed failed"
[[ "$failed" -eq 0 ]]
