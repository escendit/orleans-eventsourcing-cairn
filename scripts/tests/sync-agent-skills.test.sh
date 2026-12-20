#!/usr/bin/env bash
# Tests for scripts/sync-agent-skills.sh.
#
# Each test copies .agents/, .claude/ and scripts/ into a fresh temporary root and
# runs the copied script there, so the working tree is never modified. Tests that
# sync or check need network access to github.com and codeload.github.com.
#
# Ported unchanged from escendit/orleans-streaming-nats
# (scripts/tests/sync-agent-skills.test.sh @ 79a853a), which ported it from
# escendit/platform @ 85096da. The hand-written agent the tests protect is
# csharp-developer. Test names and helpers follow the shell conventions in
# docs/agents/build.md -> Shell scripts.
#
# Usage: scripts/tests/sync-agent-skills.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

# Appended to a vendored or generated file to simulate a local edit.
TAMPERED="tampered"

passed=0
failed=0
ROOT=""
OUT=""
STATUS=0

# A dotnet/skills commit on main that the plugin tests vendor. Fixed on purpose,
# so the tests don't depend on the commit currently in the lock file.
PLUGIN_SHA="be664fd4c036057473bf46a31023b243a45e00d4"
# A commit that exists on GitHub but isn't on dotnet/skills main.
FOREIGN_SHA="066b68af2c22e36803622e6fd733435cbda5d07c"

# Creates a fresh copy of the repository's .agents/, .claude/ and scripts/ in $ROOT.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  cp -R "$REPO_ROOT/.agents" "$ROOT/.agents"
  cp -R "$REPO_ROOT/.claude" "$ROOT/.claude"
  cp -R "$REPO_ROOT/scripts" "$ROOT/scripts"
}

# Replaces the copied lock and vendored files with a lock that only lists the
# dotnet-test plugin, so the plugin tests run on their own. Takes the SHA.
use_plugin_only_lock() {
  local sha="${1:-$PLUGIN_SHA}" notice agent
  # Remove the committed plugins' agent copies too; without their notices, sync
  # would rightly treat them as hand-written and refuse to overwrite them.
  for notice in "$ROOT"/.agents/plugins/*/UPSTREAM.md; do
    [[ -f "$notice" ]] || continue
    while IFS= read -r agent; do
      rm -f "$ROOT/.claude/agents/$agent.md"
    done < <(sed -n "s/^| \`\.claude\/agents\/\([a-z0-9-]*\)\.md\` |.*/\1/p" "$notice")
  done
  rm -rf "$ROOT/.agents/skills" "$ROOT/.agents/plugins" "$ROOT/.agents/agents"
  jq -n --arg sha "$sha" '{skills: [{
    name: "dotnet-test",
    kind: "plugin",
    repository: "dotnet/skills",
    ref: "main",
    sha: $sha,
    path: "plugins/dotnet-test",
    license: "MIT"
  }]}' > "$ROOT/.agents/vendor.lock.json"
}

# Like use_plugin_only_lock, then fills $ROOT with the synced plugin. The first
# call syncs into a shared seed; later calls copy it, so upstream is downloaded once.
use_synced_plugin() {
  local seed="$WORK/plugin-seed"
  use_plugin_only_lock
  if [[ ! -d "$seed" ]]; then
    "$ROOT/scripts/sync-agent-skills.sh" > /dev/null 2>&1 || fail "seeding the plugin sync failed"
    mkdir -p "$seed.tmp"
    cp -R "$ROOT/.agents" "$ROOT/.claude" "$seed.tmp/"
    mv "$seed.tmp" "$seed"
  fi
  rm -rf "$ROOT/.agents" "$ROOT/.claude"
  cp -R "$seed/.agents" "$seed/.claude" "$ROOT/"
}

# The upstream agent that the agent tests vendor, and its path in dotnet/skills.
AGENT_NAME="optimizing-dotnet-performance"
AGENT_PATH="plugins/dotnet-diag/agents/$AGENT_NAME.agent.md"

# Replaces the copied lock and vendored files with a lock that only lists one
# upstream agent file, so the agent tests run on their own. Takes the name.
use_agent_only_lock() {
  local name="${1:-$AGENT_NAME}"
  rm -rf "$ROOT/.agents/skills" "$ROOT/.agents/plugins" "$ROOT/.agents/agents"
  jq -n --arg name "$name" --arg path "$AGENT_PATH" --arg sha "$PLUGIN_SHA" '{skills: [{
    name: $name,
    kind: "agent",
    repository: "dotnet/skills",
    ref: "main",
    sha: $sha,
    path: $path,
    license: "MIT"
  }]}' > "$ROOT/.agents/vendor.lock.json"
}

# Like use_agent_only_lock, then fills $ROOT with the synced agent. The first call
# syncs into a shared seed; later calls copy it, so upstream is downloaded once.
use_synced_agent() {
  local seed="$WORK/agent-seed"
  use_agent_only_lock
  if [[ ! -d "$seed" ]]; then
    "$ROOT/scripts/sync-agent-skills.sh" > /dev/null 2>&1 || fail "seeding the agent sync failed"
    mkdir -p "$seed.tmp"
    cp -R "$ROOT/.agents" "$ROOT/.claude" "$seed.tmp/"
    mv "$seed.tmp" "$seed"
  fi
  rm -rf "$ROOT/.agents" "$ROOT/.claude"
  cp -R "$seed/.agents" "$seed/.claude" "$ROOT/"
}

# Runs the copied sync script with the given arguments; captures output and status.
run_sync() {
  STATUS=0
  OUT="$("$ROOT/scripts/sync-agent-skills.sh" "$@" 2>&1)" || STATUS=$?
}

# Rewrites one field of the first lock entry in the copied lock file.
set_lock_field() {
  local field="$1" value="$2" lock="$ROOT/.agents/vendor.lock.json"
  jq --arg f "$field" --arg v "$value" '.skills[0][$f] = $v' "$lock" > "$lock.tmp"
  mv "$lock.tmp" "$lock"
}

# Deletes one field of the first lock entry in the copied lock file.
delete_lock_field() {
  local field="$1" lock="$ROOT/.agents/vendor.lock.json"
  jq --arg f "$field" 'del(.skills[0][$f])' "$lock" > "$lock.tmp"
  mv "$lock.tmp" "$lock"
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

given_committed_tree_when_checking_then_succeeds() {
  run_sync --check
  expect_status 0
}

given_modified_vendored_file_when_checking_then_reports_drift() {
  echo "$TAMPERED" >> "$ROOT/.agents/skills/orleans/SKILL.md"
  run_sync --check
  expect_status 1
  expect_output "differs from upstream"
}

given_extra_file_in_skill_when_checking_then_reports_drift() {
  echo "extra" > "$ROOT/.agents/skills/orleans/EXTRA.md"
  run_sync --check
  expect_status 1
  expect_output "differs from upstream"
}

given_skill_not_in_lock_when_checking_then_reports_orphan() {
  mkdir -p "$ROOT/.agents/skills/stray"
  echo "stray" > "$ROOT/.agents/skills/stray/SKILL.md"
  run_sync --check
  expect_status 1
  expect_output "not listed in"
}

given_short_sha_when_syncing_then_rejects_lock_before_download() {
  set_lock_field sha "066b68af"
  run_sync
  expect_status 2
  expect_output "invalid sha"
}

given_uppercase_sha_when_syncing_then_rejects_lock() {
  set_lock_field sha "066B68AF2C22E36803622E6FD733435CBDA5D07C"
  run_sync
  expect_status 2
  expect_output "invalid sha"
}

given_tag_pointing_elsewhere_when_syncing_then_refuses_to_replace() {
  set_lock_field tag "catalog-v2026.12.5.0"
  local before
  before="$(cat "$ROOT/.agents/skills/orleans/SKILL.md")"
  run_sync
  expect_status 1
  expect_output "does not point at"
  [[ "$(cat "$ROOT/.agents/skills/orleans/SKILL.md")" == "$before" ]] \
    || fail "vendored files changed although the tag check failed"
}

given_path_with_parent_segment_when_syncing_then_rejects_lock() {
  set_lock_field path "catalog/../../etc"
  run_sync
  expect_status 2
  expect_output "invalid path"
}

given_absolute_path_when_syncing_then_rejects_lock() {
  set_lock_field path "/etc"
  run_sync
  expect_status 2
  expect_output "invalid path"
}

given_name_with_slash_when_syncing_then_rejects_lock() {
  set_lock_field name "../orleans"
  run_sync
  expect_status 2
  expect_output "invalid name"
}

given_repository_with_extra_segment_when_syncing_then_rejects_lock() {
  set_lock_field repository "managedcode/dotnet-skills/../x"
  run_sync
  expect_status 2
  expect_output "invalid repository"
}

given_tag_with_shell_characters_when_syncing_then_rejects_lock() {
  set_lock_field tag 'catalog;rm -rf'
  run_sync
  expect_status 2
  expect_output "invalid tag"
}

given_missing_lock_file_when_syncing_then_fails() {
  rm "$ROOT/.agents/vendor.lock.json"
  run_sync
  expect_status 2
  expect_output "lock file not found"
}

given_non_object_lock_entry_when_syncing_then_rejects_lock() {
  echo '{"skills": [1]}' > "$ROOT/.agents/vendor.lock.json"
  run_sync
  expect_status 2
  expect_output "must be JSON with a \"skills\" array of objects"
}

given_unknown_option_when_running_then_prints_usage() {
  run_sync --bogus
  expect_status 2
  expect_output "Usage:"
}

given_empty_skills_directory_when_syncing_then_recreates_committed_files() {
  rm -rf "$ROOT/.agents/skills"
  run_sync
  expect_status 0
  diff -r "$REPO_ROOT/.agents/skills" "$ROOT/.agents/skills" > /dev/null \
    || fail "synced files differ from the committed files"
}

given_synced_skill_when_inspecting_then_upstream_notice_records_pin_and_license() {
  local notice="$REPO_ROOT/.agents/skills/orleans/UPSTREAM.md"
  [[ -f "$notice" ]] || fail "UPSTREAM.md is missing"
  grep -qF "066b68af2c22e36803622e6fd733435cbda5d07c" "$notice" || fail "UPSTREAM.md lacks the SHA"
  grep -qF "catalog-v2026.12.6.0" "$notice" || fail "UPSTREAM.md lacks the tag"
  grep -qF "MIT License" "$notice" || fail "UPSTREAM.md lacks the MIT notice"
  grep -qF "Do not edit" "$notice" || fail "UPSTREAM.md lacks the do-not-edit warning"
}

given_invalid_kind_when_syncing_then_rejects_lock() {
  set_lock_field kind "bundle"
  run_sync
  expect_status 2
  expect_output "invalid kind"
}

given_entry_with_tag_and_ref_when_syncing_then_rejects_lock() {
  set_lock_field ref "main"
  run_sync
  expect_status 2
  expect_output "exactly one of"
}

given_entry_without_tag_or_ref_when_syncing_then_rejects_lock() {
  delete_lock_field tag
  run_sync
  expect_status 2
  expect_output "exactly one of"
}

given_ref_with_shell_characters_when_syncing_then_rejects_lock() {
  use_plugin_only_lock
  set_lock_field ref 'main;rm -rf'
  run_sync
  expect_status 2
  expect_output "invalid ref"
}

given_sha_not_reachable_from_ref_when_syncing_then_refuses_to_replace() {
  use_plugin_only_lock "$FOREIGN_SHA"
  run_sync
  expect_status 1
  expect_output "is not reachable from branch main"
  [[ ! -e "$ROOT/.agents/plugins" ]] || fail "files were written although the ref check failed"
  [[ ! -e "$ROOT/.claude/agents/test-engineer.md" ]] \
    || fail "an agent copy was written although the ref check failed"
}

given_plugin_entry_when_syncing_then_vendors_plugin_and_generates_copies() {
  use_plugin_only_lock
  run_sync
  expect_status 0
  local plugin="$ROOT/.agents/plugins/dotnet-test"
  [[ -f "$plugin/plugin.json" ]] || fail "plugin.json was not vendored"
  [[ -f "$plugin/.claude-plugin/plugin.json" ]] || fail "dot-directories were not vendored"
  cmp -s "$plugin/agents/test-engineer.agent.md" "$ROOT/.claude/agents/test-engineer.md" \
    || fail ".claude/agents/test-engineer.md is not an unchanged copy"
  cmp -s "$plugin/skills/run-tests/SKILL.md" "$ROOT/.agents/skills/run-tests/SKILL.md" \
    || fail ".agents/skills/run-tests is not an unchanged copy"
  [[ "$(find "$ROOT/.claude/agents" -name 'code-testing-*.md' | wc -l)" -eq 7 ]] \
    || fail "expected 7 code-testing-* agent copies"
  cmp -s "$REPO_ROOT/.claude/agents/csharp-developer.md" "$ROOT/.claude/agents/csharp-developer.md" \
    || fail "a hand-written agent was changed"
  [[ -z "$(find "$plugin" -type f -perm /111)" ]] || fail "vendored files are executable"
}

given_synced_plugin_when_checking_then_succeeds() {
  use_synced_plugin
  run_sync --check
  expect_status 0
  expect_output "ok: .agents/plugins/dotnet-test matches dotnet/skills@main"
}

given_synced_plugin_when_inspecting_then_upstream_notice_records_ref_sha_license_and_copies() {
  use_synced_plugin
  local notice="$ROOT/.agents/plugins/dotnet-test/UPSTREAM.md"
  grep -qF "$PLUGIN_SHA" "$notice" || fail "UPSTREAM.md lacks the SHA"
  grep -qF "| Branch | \`main\` |" "$notice" || fail "UPSTREAM.md lacks the branch"
  grep -qF "The MIT License (MIT)" "$notice" || fail "UPSTREAM.md lacks the MIT notice"
  grep -qF "| \`.claude/agents/test-engineer.md\` | \`agents/test-engineer.agent.md\` |" "$notice" \
    || fail "UPSTREAM.md doesn't list the generated agent copy"
  grep -qF "| \`.agents/skills/run-tests/\` | \`skills/run-tests/\` |" "$notice" \
    || fail "UPSTREAM.md doesn't list the generated skill copy"
  grep -qF "Do not edit" "$ROOT/.agents/skills/run-tests/UPSTREAM.md" \
    || fail "the generated skill copy lacks its do-not-edit notice"
}

given_modified_plugin_file_when_checking_then_reports_drift() {
  use_synced_plugin
  echo "$TAMPERED" >> "$ROOT/.agents/plugins/dotnet-test/OVERLAYS.md"
  run_sync --check
  expect_status 1
  expect_output ".agents/plugins/dotnet-test differs from upstream"
}

given_modified_generated_agent_when_checking_then_reports_drift() {
  use_synced_plugin
  echo "$TAMPERED" >> "$ROOT/.claude/agents/code-testing-implementer.md"
  run_sync --check
  expect_status 1
  expect_output ".claude/agents/code-testing-implementer.md differs from"
}

given_missing_generated_agent_when_checking_then_reports_drift() {
  use_synced_plugin
  rm "$ROOT/.claude/agents/test-engineer.md"
  run_sync --check
  expect_status 1
  expect_output ".claude/agents/test-engineer.md is missing"
}

given_modified_generated_skill_when_checking_then_reports_drift() {
  use_synced_plugin
  echo "$TAMPERED" >> "$ROOT/.agents/skills/run-tests/SKILL.md"
  run_sync --check
  expect_status 1
  expect_output ".agents/skills/run-tests differs from"
}

given_plugin_not_in_lock_when_checking_then_reports_orphan() {
  use_synced_plugin
  mkdir -p "$ROOT/.agents/plugins/stray"
  echo "{}" > "$ROOT/.agents/plugins/stray/plugin.json"
  run_sync --check
  expect_status 1
  expect_output ".agents/plugins/stray is not listed in"
}

given_hand_written_agent_with_same_name_when_syncing_then_refuses_to_overwrite() {
  use_plugin_only_lock
  echo "hand-written" > "$ROOT/.claude/agents/test-engineer.md"
  run_sync
  expect_status 1
  expect_output "refusing to overwrite .claude/agents/test-engineer.md"
  [[ "$(cat "$ROOT/.claude/agents/test-engineer.md")" == "hand-written" ]] \
    || fail "the hand-written agent was overwritten"
  [[ ! -e "$ROOT/.agents/plugins" ]] || fail "files were written although sync refused"
}

given_hand_written_skill_with_same_name_when_syncing_then_refuses_to_overwrite() {
  use_plugin_only_lock
  mkdir -p "$ROOT/.agents/skills/run-tests"
  echo "hand-written" > "$ROOT/.agents/skills/run-tests/SKILL.md"
  run_sync
  expect_status 1
  expect_output "refusing to overwrite .agents/skills/run-tests"
  [[ "$(cat "$ROOT/.agents/skills/run-tests/SKILL.md")" == "hand-written" ]] \
    || fail "the hand-written skill was overwritten"
}

given_copy_no_longer_upstream_when_syncing_then_removes_stale_copies() {
  use_synced_plugin
  local notice="$ROOT/.agents/plugins/dotnet-test/UPSTREAM.md"
  {
    echo "| \`.claude/agents/retired-agent.md\` | \`agents/retired-agent.agent.md\` | none |"
    echo "| \`.agents/skills/retired-skill/\` | \`skills/retired-skill/\` | adds \`UPSTREAM.md\` |"
  } >> "$notice"
  echo "old" > "$ROOT/.claude/agents/retired-agent.md"
  mkdir -p "$ROOT/.agents/skills/retired-skill"
  echo "old" > "$ROOT/.agents/skills/retired-skill/SKILL.md"
  run_sync
  expect_status 0
  [[ ! -e "$ROOT/.claude/agents/retired-agent.md" ]] || fail "the stale agent copy was kept"
  [[ ! -e "$ROOT/.agents/skills/retired-skill" ]] || fail "the stale skill copy was kept"
  [[ -f "$ROOT/.claude/agents/csharp-developer.md" ]] || fail "a hand-written agent was removed"
}

given_agent_entry_when_syncing_then_vendors_agent_file_without_generated_copy() {
  use_agent_only_lock
  local agents_before
  agents_before="$(find "$ROOT/.claude/agents" -mindepth 1 | sort)"
  run_sync
  expect_status 0
  local dir="$ROOT/.agents/agents/$AGENT_NAME"
  [[ -f "$dir/$AGENT_NAME.agent.md" ]] || fail "the agent file was not vendored"
  # C collation, so the expected order doesn't depend on the runner's locale.
  [[ "$(find "$dir" -mindepth 1 -printf "%P\n" | LC_ALL=C sort | tr "\n" " ")" == "UPSTREAM.md $AGENT_NAME.agent.md " ]] \
    || fail "expected only the agent file and UPSTREAM.md in $dir"
  [[ "$(find "$ROOT/.claude/agents" -mindepth 1 | sort)" == "$agents_before" ]] \
    || fail ".claude/agents/ changed, but an agent entry generates no copy"
  [[ -z "$(find "$dir" -type f -perm /111)" ]] || fail "vendored files are executable"
}

given_synced_agent_when_inspecting_then_upstream_notice_records_ref_sha_and_license() {
  use_synced_agent
  local notice="$ROOT/.agents/agents/$AGENT_NAME/UPSTREAM.md"
  grep -qF "# Vendored agent: $AGENT_NAME" "$notice" || fail "UPSTREAM.md lacks the agent heading"
  grep -qF "$PLUGIN_SHA" "$notice" || fail "UPSTREAM.md lacks the SHA"
  grep -qF "| Path | \`$AGENT_PATH\` |" "$notice" || fail "UPSTREAM.md lacks the path"
  grep -qF "| Branch | \`main\` |" "$notice" || fail "UPSTREAM.md lacks the branch"
  grep -qF "The MIT License (MIT)" "$notice" || fail "UPSTREAM.md lacks the MIT notice"
  grep -qF "Do not edit" "$notice" || fail "UPSTREAM.md lacks the do-not-edit warning"
}

given_synced_agent_when_checking_then_succeeds() {
  use_synced_agent
  run_sync --check
  expect_status 0
  expect_output "ok: .agents/agents/$AGENT_NAME matches dotnet/skills@main"
}

given_modified_vendored_agent_when_checking_then_reports_drift() {
  use_synced_agent
  echo "$TAMPERED" >> "$ROOT/.agents/agents/$AGENT_NAME/$AGENT_NAME.agent.md"
  run_sync --check
  expect_status 1
  expect_output ".agents/agents/$AGENT_NAME differs from upstream"
}

given_agent_not_in_lock_when_checking_then_reports_orphan() {
  use_synced_agent
  mkdir -p "$ROOT/.agents/agents/stray"
  echo "stray" > "$ROOT/.agents/agents/stray/stray.agent.md"
  run_sync --check
  expect_status 1
  expect_output ".agents/agents/stray is not listed in"
}

given_agent_path_not_agent_file_when_syncing_then_rejects_lock() {
  use_agent_only_lock
  set_lock_field path "plugins/dotnet-diag/skills/microbenchmarking"
  run_sync
  expect_status 2
  expect_output "must end in .agent.md"
}

given_agent_name_not_matching_upstream_when_syncing_then_refuses_to_vendor() {
  use_agent_only_lock "renamed-agent"
  run_sync
  expect_status 1
  expect_output "is named '$AGENT_NAME' upstream, not 'renamed-agent'"
  [[ ! -e "$ROOT/.agents/agents" ]] || fail "files were written although the name check failed"
}

tests=(
  given_committed_tree_when_checking_then_succeeds
  given_modified_vendored_file_when_checking_then_reports_drift
  given_extra_file_in_skill_when_checking_then_reports_drift
  given_skill_not_in_lock_when_checking_then_reports_orphan
  given_short_sha_when_syncing_then_rejects_lock_before_download
  given_uppercase_sha_when_syncing_then_rejects_lock
  given_tag_pointing_elsewhere_when_syncing_then_refuses_to_replace
  given_path_with_parent_segment_when_syncing_then_rejects_lock
  given_absolute_path_when_syncing_then_rejects_lock
  given_name_with_slash_when_syncing_then_rejects_lock
  given_repository_with_extra_segment_when_syncing_then_rejects_lock
  given_tag_with_shell_characters_when_syncing_then_rejects_lock
  given_missing_lock_file_when_syncing_then_fails
  given_non_object_lock_entry_when_syncing_then_rejects_lock
  given_unknown_option_when_running_then_prints_usage
  given_empty_skills_directory_when_syncing_then_recreates_committed_files
  given_synced_skill_when_inspecting_then_upstream_notice_records_pin_and_license
  given_invalid_kind_when_syncing_then_rejects_lock
  given_entry_with_tag_and_ref_when_syncing_then_rejects_lock
  given_entry_without_tag_or_ref_when_syncing_then_rejects_lock
  given_ref_with_shell_characters_when_syncing_then_rejects_lock
  given_sha_not_reachable_from_ref_when_syncing_then_refuses_to_replace
  given_plugin_entry_when_syncing_then_vendors_plugin_and_generates_copies
  given_synced_plugin_when_checking_then_succeeds
  given_synced_plugin_when_inspecting_then_upstream_notice_records_ref_sha_license_and_copies
  given_modified_plugin_file_when_checking_then_reports_drift
  given_modified_generated_agent_when_checking_then_reports_drift
  given_missing_generated_agent_when_checking_then_reports_drift
  given_modified_generated_skill_when_checking_then_reports_drift
  given_plugin_not_in_lock_when_checking_then_reports_orphan
  given_hand_written_agent_with_same_name_when_syncing_then_refuses_to_overwrite
  given_hand_written_skill_with_same_name_when_syncing_then_refuses_to_overwrite
  given_copy_no_longer_upstream_when_syncing_then_removes_stale_copies
  given_agent_entry_when_syncing_then_vendors_agent_file_without_generated_copy
  given_synced_agent_when_inspecting_then_upstream_notice_records_ref_sha_and_license
  given_synced_agent_when_checking_then_succeeds
  given_modified_vendored_agent_when_checking_then_reports_drift
  given_agent_not_in_lock_when_checking_then_reports_orphan
  given_agent_path_not_agent_file_when_syncing_then_rejects_lock
  given_agent_name_not_matching_upstream_when_syncing_then_refuses_to_vendor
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
