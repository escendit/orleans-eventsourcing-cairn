#!/usr/bin/env bash
# Tests for scripts/release-check.sh, the checks of the release workflows.
#
# The script never touches the network: the workflows fetch the nuget.org index
# and the GitHub releases, and pass them in. The on-main tests build a throwaway
# git repository in a temporary directory, isolated from the user's and the
# system's git configuration.
#
# Needs bash, git, and jq.
#
# Usage: scripts/tests/release-check.test.sh
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SCRIPT="$REPO_ROOT/scripts/release-check.sh"
readonly VERSION="10.4.2"
readonly REVISION_VERSION="10.4.2.1"
readonly TAG="v10.4.2"
readonly RC_SUFFIX="rc.1"
readonly RC_VERSION="$VERSION-$RC_SUFFIX"
readonly CMD_TAG="tag"
readonly CMD_UNPUBLISHED="unpublished"
readonly CMD_ON_MAIN="on-main"
readonly CMD_DRAFT_VERSION="draft-version"
readonly CMD_PRERELEASE_VERSION="prerelease-version"
readonly CMD_BASELINE="baseline"
readonly MAIN_BRANCH="main"

passed=0
failed=0
OUT=""
ERR=""
STATUS=0

# Runs the script with the given arguments and stdin, and records stdout, stderr,
# and the exit status.
# Arguments: stdin, then the script's arguments.
run_check() {
  local input="$1"
  shift
  local err_file
  err_file="$(mktemp)"
  STATUS=0
  OUT="$(printf '%s' "$input" | "$SCRIPT" "$@" 2>"$err_file")" || STATUS=$?
  ERR="$(cat "$err_file")"
  rm -f "$err_file"
}

fail() {
  local message="$1"
  echo "    $message"
  echo "    exit status: $STATUS"
  printf '    stdout: %s\n' "${OUT//$'\n'/$'\n            '}"
  printf '    stderr: %s\n' "${ERR//$'\n'/$'\n            '}"
  return 1
}

expect_success() {
  [[ "$STATUS" -eq 0 ]] || fail "expected exit status 0"
}

expect_failure() {
  [[ "$STATUS" -ne 0 ]] || fail "expected a non-zero exit status"
}

expect_stdout() {
  local expected="$1"
  [[ "$OUT" == "$expected" ]] || fail "expected stdout: $expected"
}

expect_error() {
  local expected="$1"
  grep -qF -- "::error::" <<< "$ERR" || fail "expected a ::error:: annotation on stderr"
  grep -qF -- "$expected" <<< "$ERR" || fail "expected stderr to contain: $expected"
}

# Prints a nuget.org flat container index with the given versions.
index_of() {
  local versions=("$@")
  if [[ "${#versions[@]}" -eq 0 ]]; then
    printf '{"versions":[]}'
    return
  fi
  printf '%s\n' "${versions[@]}" | jq -R . | jq -cs '{versions: .}'
}

# Runs git in the fixture repository, isolated from the user's and the system's
# git configuration (hooks, signing, templates), with a fixed identity.
fixture_git() {
  GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 \
    GIT_AUTHOR_NAME=fixture GIT_AUTHOR_EMAIL=fixture@example.invalid \
    GIT_COMMITTER_NAME=fixture GIT_COMMITTER_EMAIL=fixture@example.invalid \
    git -C "$FIXTURE" "$@"
}

# Creates a repository in $FIXTURE: two commits on main, tagged v10.4.2 (on
# main) and a commit on a side branch, tagged v10.4.2.1 (off main).
create_fixture() {
  FIXTURE="$(mktemp -d)"
  fixture_git init -q -b "$MAIN_BRANCH"
  fixture_git commit -q --allow-empty -m "first"
  fixture_git commit -q --allow-empty -m "second"
  fixture_git tag "$TAG"
  fixture_git checkout -q -b side
  fixture_git commit -q --allow-empty -m "side"
  fixture_git tag "v$REVISION_VERSION"
  fixture_git checkout -q "$MAIN_BRANCH"
}

# Runs the on-main check inside the fixture repository.
run_on_main() {
  local tag="$1"
  local err_file
  err_file="$(mktemp)"
  STATUS=0
  OUT="$(cd "$FIXTURE" && GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 \
    "$SCRIPT" "$CMD_ON_MAIN" "$tag" "$MAIN_BRANCH" 2>"$err_file")" || STATUS=$?
  ERR="$(cat "$err_file")"
  rm -f "$err_file"
  rm -rf "$FIXTURE"
}

# Runs the baseline command inside the fixture repository.
run_baseline() {
  local last_tag="$1"
  local err_file
  err_file="$(mktemp)"
  STATUS=0
  OUT="$(cd "$FIXTURE" && GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 \
    "$SCRIPT" "$CMD_BASELINE" "$last_tag" 2>"$err_file")" || STATUS=$?
  ERR="$(cat "$err_file")"
  rm -f "$err_file"
  rm -rf "$FIXTURE"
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

# --- tag ---------------------------------------------------------------------

given_matching_tag_when_checking_tag_then_succeeds() {
  run_check "" "$CMD_TAG" "$TAG" "$VERSION" false
  expect_success
  expect_stdout ""
}

given_tag_without_v_prefix_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$VERSION" "$VERSION" false
  expect_failure
  expect_error "$TAG"
}

given_tag_for_other_version_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "v10.4.3" "$VERSION" false
  expect_failure
  expect_error "v10.4.3"
}

given_revision_version_and_matching_tag_when_checking_tag_then_succeeds() {
  run_check "" "$CMD_TAG" "v$REVISION_VERSION" "$REVISION_VERSION" false
  expect_success
}

given_prerelease_tag_and_flag_when_checking_tag_then_prints_suffix() {
  run_check "" "$CMD_TAG" "$TAG-$RC_SUFFIX" "$VERSION" true
  expect_success
  expect_stdout "$RC_SUFFIX"
}

given_prerelease_tag_of_revision_when_checking_tag_then_prints_suffix() {
  run_check "" "$CMD_TAG" "v$REVISION_VERSION-rc.12" "$REVISION_VERSION" true
  expect_success
  expect_stdout "rc.12"
}

given_prerelease_tag_without_flag_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG-$RC_SUFFIX" "$VERSION" false
  expect_failure
  expect_error "pre-release"
}

given_stable_tag_with_prerelease_flag_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG" "$VERSION" true
  expect_failure
  expect_error "pre-release"
}

given_beta_suffix_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG-beta.1" "$VERSION" true
  expect_failure
  expect_error "rc."
}

given_rc_zero_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG-rc.0" "$VERSION" true
  expect_failure
  expect_error "rc."
}

given_rc_with_leading_zero_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG-rc.01" "$VERSION" true
  expect_failure
  expect_error "rc."
}

given_invalid_prerelease_flag_when_checking_tag_then_fails() {
  run_check "" "$CMD_TAG" "$TAG" "$VERSION" yes
  expect_failure
  expect_error "true or false"
}

# --- unpublished -------------------------------------------------------------

given_no_package_on_nuget_when_checking_unpublished_then_succeeds() {
  run_check "" "$CMD_UNPUBLISHED" "$VERSION"
  expect_success
}

given_version_not_in_index_when_checking_unpublished_then_succeeds() {
  run_check "$(index_of "10.4.1" "$RC_VERSION")" "$CMD_UNPUBLISHED" "$VERSION"
  expect_success
}

given_empty_index_when_checking_unpublished_then_succeeds() {
  run_check "$(index_of)" "$CMD_UNPUBLISHED" "$VERSION"
  expect_success
}

given_version_in_index_when_checking_unpublished_then_fails() {
  run_check "$(index_of "10.4.1" "$VERSION")" "$CMD_UNPUBLISHED" "$VERSION"
  expect_failure
  expect_error "$VERSION is already on nuget.org"
}

given_version_in_index_with_different_case_when_checking_unpublished_then_fails() {
  run_check "$(index_of "$RC_VERSION")" "$CMD_UNPUBLISHED" "10.4.2-RC.1"
  expect_failure
  expect_error "already on nuget.org"
}

given_trailing_zero_revision_in_index_when_checking_unpublished_then_fails() {
  run_check "$(index_of "$VERSION")" "$CMD_UNPUBLISHED" "10.4.2.0"
  expect_failure
  expect_error "already on nuget.org"
}

given_trailing_zero_revision_of_prerelease_when_checking_unpublished_then_fails() {
  run_check "$(index_of "$RC_VERSION")" "$CMD_UNPUBLISHED" "10.4.2.0-rc.1"
  expect_failure
  expect_error "already on nuget.org"
}

given_prerelease_in_index_when_checking_unpublished_then_fails() {
  run_check "$(index_of "$RC_VERSION")" "$CMD_UNPUBLISHED" "$RC_VERSION"
  expect_failure
  expect_error "$RC_VERSION"
}

given_malformed_index_when_checking_unpublished_then_fails() {
  run_check "<html>not json</html>" "$CMD_UNPUBLISHED" "$VERSION"
  expect_failure
  expect_error "index"
}

# --- on-main -----------------------------------------------------------------

given_tag_on_main_when_checking_on_main_then_succeeds() {
  create_fixture
  run_on_main "$TAG"
  expect_success
}

given_tag_off_main_when_checking_on_main_then_fails() {
  create_fixture
  run_on_main "v$REVISION_VERSION"
  expect_failure
  expect_error "v$REVISION_VERSION"
}

given_unknown_tag_when_checking_on_main_then_fails() {
  create_fixture
  run_on_main "v9.9.9"
  expect_failure
  expect_error "v9.9.9"
}

# --- draft-version -----------------------------------------------------------

given_unreleased_version_when_drafting_then_version_is_unchanged() {
  run_check "" "$CMD_DRAFT_VERSION" "$VERSION" false
  expect_success
  expect_stdout "$VERSION"
}

given_released_version_when_drafting_then_first_revision_is_proposed() {
  run_check "" "$CMD_DRAFT_VERSION" "$VERSION" true
  expect_success
  expect_stdout "$REVISION_VERSION"
}

given_released_revision_when_drafting_then_next_revision_is_proposed() {
  run_check "" "$CMD_DRAFT_VERSION" "$REVISION_VERSION" true
  expect_success
  expect_stdout "10.4.2.2"
}

given_invalid_released_flag_when_drafting_then_fails() {
  run_check "" "$CMD_DRAFT_VERSION" "$VERSION" maybe
  expect_failure
  expect_error "true or false"
}

given_malformed_version_when_drafting_then_fails() {
  run_check "" "$CMD_DRAFT_VERSION" "10.4" false
  expect_failure
  expect_error "10.4"
}

# --- prerelease-version ------------------------------------------------------

given_no_published_rc_when_proposing_prerelease_then_rc_1() {
  run_check "$TAG"$'\n'"v10.4.1" "$CMD_PRERELEASE_VERSION" "$VERSION"
  expect_success
  expect_stdout "$VERSION-$RC_SUFFIX"
}

given_no_published_release_when_proposing_prerelease_then_rc_1() {
  run_check "" "$CMD_PRERELEASE_VERSION" "$VERSION"
  expect_success
  expect_stdout "$VERSION-$RC_SUFFIX"
}

given_published_rcs_when_proposing_prerelease_then_next_rc() {
  run_check "$TAG-rc.2"$'\n'"$TAG-rc.1" "$CMD_PRERELEASE_VERSION" "$VERSION"
  expect_success
  expect_stdout "$VERSION-rc.3"
}

given_rc_9_and_rc_10_when_proposing_prerelease_then_order_is_numeric() {
  run_check "$TAG-rc.10"$'\n'"$TAG-rc.9" "$CMD_PRERELEASE_VERSION" "$VERSION"
  expect_success
  expect_stdout "$VERSION-rc.11"
}

given_rcs_of_other_base_when_proposing_prerelease_then_they_are_ignored() {
  run_check "v10.4.1-rc.3"$'\n'"v$REVISION_VERSION-rc.2"$'\n'"$TAG-rc.1" "$CMD_PRERELEASE_VERSION" "$VERSION"
  expect_success
  expect_stdout "$VERSION-rc.2"
}

given_malformed_base_when_proposing_prerelease_then_fails() {
  run_check "" "$CMD_PRERELEASE_VERSION" "$TAG"
  expect_failure
  expect_error "$TAG"
}

# --- baseline ----------------------------------------------------------------

given_last_tag_when_resolving_baseline_then_tag_is_unchanged() {
  create_fixture
  run_baseline "$TAG"
  expect_success
  expect_stdout "$TAG"
}

given_no_last_tag_when_resolving_baseline_then_root_commit() {
  create_fixture
  local root
  root="$(fixture_git rev-list --max-parents=0 HEAD)"
  run_baseline ""
  expect_success
  expect_stdout "$root"
}

given_unrelated_histories_when_resolving_baseline_then_fails() {
  create_fixture
  fixture_git checkout -q --orphan other
  fixture_git commit -q --allow-empty -m "other root"
  fixture_git checkout -q "$MAIN_BRANCH"
  fixture_git merge -q --no-edit --allow-unrelated-histories other
  run_baseline ""
  expect_failure
  expect_error "root"
}

given_shallow_clone_when_resolving_baseline_then_fails() {
  create_fixture
  local origin="$FIXTURE"
  FIXTURE="$(mktemp -d)"
  GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1 \
    git clone -q --depth 1 --branch "$MAIN_BRANCH" "file://$origin" "$FIXTURE"
  rm -rf "$origin"
  run_baseline ""
  expect_failure
  expect_error "shallow"
}

given_missing_last_tag_argument_when_resolving_baseline_then_fails() {
  run_check "" "$CMD_BASELINE"
  expect_failure
  expect_error "usage"
}

# --- usage -------------------------------------------------------------------

given_unknown_subcommand_when_running_then_fails() {
  run_check "" "publish" "$VERSION"
  expect_failure
  expect_error "publish"
}

given_missing_arguments_when_running_then_fails() {
  run_check "" "$CMD_TAG" "$TAG"
  expect_failure
  expect_error "usage"
}

given_no_arguments_when_running_then_fails() {
  run_check ""
  expect_failure
  expect_error "usage"
}

tests=(
  given_matching_tag_when_checking_tag_then_succeeds
  given_tag_without_v_prefix_when_checking_tag_then_fails
  given_tag_for_other_version_when_checking_tag_then_fails
  given_revision_version_and_matching_tag_when_checking_tag_then_succeeds
  given_prerelease_tag_and_flag_when_checking_tag_then_prints_suffix
  given_prerelease_tag_of_revision_when_checking_tag_then_prints_suffix
  given_prerelease_tag_without_flag_when_checking_tag_then_fails
  given_stable_tag_with_prerelease_flag_when_checking_tag_then_fails
  given_beta_suffix_when_checking_tag_then_fails
  given_rc_zero_when_checking_tag_then_fails
  given_rc_with_leading_zero_when_checking_tag_then_fails
  given_invalid_prerelease_flag_when_checking_tag_then_fails
  given_no_package_on_nuget_when_checking_unpublished_then_succeeds
  given_version_not_in_index_when_checking_unpublished_then_succeeds
  given_empty_index_when_checking_unpublished_then_succeeds
  given_version_in_index_when_checking_unpublished_then_fails
  given_version_in_index_with_different_case_when_checking_unpublished_then_fails
  given_trailing_zero_revision_in_index_when_checking_unpublished_then_fails
  given_trailing_zero_revision_of_prerelease_when_checking_unpublished_then_fails
  given_prerelease_in_index_when_checking_unpublished_then_fails
  given_malformed_index_when_checking_unpublished_then_fails
  given_tag_on_main_when_checking_on_main_then_succeeds
  given_tag_off_main_when_checking_on_main_then_fails
  given_unknown_tag_when_checking_on_main_then_fails
  given_unreleased_version_when_drafting_then_version_is_unchanged
  given_released_version_when_drafting_then_first_revision_is_proposed
  given_released_revision_when_drafting_then_next_revision_is_proposed
  given_invalid_released_flag_when_drafting_then_fails
  given_malformed_version_when_drafting_then_fails
  given_no_published_rc_when_proposing_prerelease_then_rc_1
  given_no_published_release_when_proposing_prerelease_then_rc_1
  given_published_rcs_when_proposing_prerelease_then_next_rc
  given_rc_9_and_rc_10_when_proposing_prerelease_then_order_is_numeric
  given_rcs_of_other_base_when_proposing_prerelease_then_they_are_ignored
  given_malformed_base_when_proposing_prerelease_then_fails
  given_last_tag_when_resolving_baseline_then_tag_is_unchanged
  given_no_last_tag_when_resolving_baseline_then_root_commit
  given_unrelated_histories_when_resolving_baseline_then_fails
  given_shallow_clone_when_resolving_baseline_then_fails
  given_missing_last_tag_argument_when_resolving_baseline_then_fails
  given_unknown_subcommand_when_running_then_fails
  given_missing_arguments_when_running_then_fails
  given_no_arguments_when_running_then_fails
)

for t in "${tests[@]}"; do
  run_test "$t"
done

echo
echo "$passed passed, $failed failed"
[[ "$failed" -eq 0 ]]
