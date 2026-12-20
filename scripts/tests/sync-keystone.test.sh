#!/usr/bin/env bash
# Tests for scripts/sync-keystone.sh.
#
# Each test copies the sync script into a fresh temporary root and runs it there,
# so the working tree is never modified. No network access: a local git
# repository stands in for escendit/keystone. Git's `url.<base>.insteadOf`,
# passed through GIT_CONFIG_* environment variables, sends the script's
# https://github.com/escendit/keystone.git to it, and GIT_ALLOW_PROTOCOL=file
# makes any other fetch fail.
#
# Usage: scripts/tests/sync-keystone.test.sh [test-name...]
set -euo pipefail

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

passed=0
failed=0
ROOT=""
OUT=""
STATUS=0
UPSTREAM=""
MAIN_SHA=""

# Commits in the fixture repository carry fixed identities and dates, and no
# user or system configuration leaks in.
export GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME="Fixture" GIT_AUTHOR_EMAIL="fixture@example.invalid"
export GIT_COMMITTER_NAME="Fixture" GIT_COMMITTER_EMAIL="fixture@example.invalid"
export GIT_AUTHOR_DATE="2026-01-01T00:00:00Z" GIT_COMMITTER_DATE="2026-01-01T00:00:00Z"
export GIT_ALLOW_PROTOCOL=file

# Runs git in the fixture's working copy, with no global configuration.
ugit() {
  HOME="$WORK/home" git -C "$UPSTREAM" -c commit.gpgsign=false -c tag.gpgsign=false \
    -c init.defaultBranch=main "$@"
}

# Creates the fixture keystone repository in $UPSTREAM with one commit on main,
# and a copy of the sync script in $ROOT with a lock that pins that commit.
setup() {
  ROOT="$(mktemp -d "$WORK/root.XXXXXX")"
  UPSTREAM="$ROOT/upstream"
  mkdir -p "$WORK/home" "$UPSTREAM/licenses" "$UPSTREAM/scripts" "$ROOT/repo/scripts"
  HOME="$WORK/home" git -c init.defaultBranch=main init -q "$UPSTREAM"
  cp "$REPO_ROOT/LICENSE" "$UPSTREAM/LICENSE"
  printf 'any MIT\n' > "$UPSTREAM/licenses/allow-list.txt"
  printf 'MIT\n' > "$UPSTREAM/licenses/spdx-ids.txt"
  printf '#!/usr/bin/env bash\necho check\n' > "$UPSTREAM/scripts/check-license-list.sh"
  printf 'not vendored\n' > "$UPSTREAM/licenses/README.md"
  ugit add -A
  ugit commit -q -m "first"
  MAIN_SHA="$(ugit rev-parse HEAD)"

  export GIT_CONFIG_COUNT=1
  export GIT_CONFIG_KEY_0="url.$UPSTREAM.insteadOf"
  export GIT_CONFIG_VALUE_0="https://github.com/escendit/keystone.git"

  cp "$REPO_ROOT/scripts/sync-keystone.sh" "$ROOT/repo/scripts/sync-keystone.sh"
  write_lock "$MAIN_SHA"
}

# Writes a lock with one entry that pins branch main at commit $1.
write_lock() {
  jq -n --arg sha "$1" '{tools: [{
    name: "licence-list",
    repository: "escendit/keystone",
    ref: "main",
    sha: $sha,
    license: "Apache-2.0",
    files: ["licenses/allow-list.txt", "licenses/spdx-ids.txt", "scripts/check-license-list.sh"]
  }]}' > "$ROOT/repo/keystone.lock.json"
}

# Applies jq filter $1 to the copied lock.
edit_lock() {
  local lock="$ROOT/repo/keystone.lock.json"
  jq "$1" "$lock" > "$lock.tmp"
  mv "$lock.tmp" "$lock"
}

# Runs the copied sync script with the given arguments; captures output and status.
run_sync() {
  STATUS=0
  OUT="$("$ROOT/repo/scripts/sync-keystone.sh" "$@" 2>&1)" || STATUS=$?
}

# Prints $1 as Markdown inline code. The backticks come from printf, so they are
# never literal in a quoted string.
code() {
  printf '\x60%s\x60' "$1"
}

# Syncs once and fails the test unless that worked.
synced() {
  run_sync
  [[ "$STATUS" -eq 0 ]] || fail "the initial sync failed"
}

fail() {
  echo "    $1"
  echo "    exit status: $STATUS"
  printf '    output: %s\n' "${OUT//$'\n'/$'\n            '}"
  return 1
}

expect_status() {
  [[ "$STATUS" -eq "$1" ]] || fail "expected exit status $1"
}

expect_output() {
  grep -qF -- "$1" <<< "$OUT" || fail "expected output to contain: $1"
}

expect_no_keystone_dir() {
  [[ ! -e "$ROOT/repo/.keystone" ]] || fail "expected .keystone/ not to exist"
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

# --- Sync --------------------------------------------------------------------

Given_ValidLock_When_Syncing_Then_CopiesTheListedFilesUnchanged() {
  run_sync
  expect_status 0
  expect_output "synced: .keystone <- escendit/keystone@main ($MAIN_SHA)"
  local file
  for file in licenses/allow-list.txt licenses/spdx-ids.txt scripts/check-license-list.sh LICENSE; do
    cmp -s "$UPSTREAM/$file" "$ROOT/repo/.keystone/$file" || fail "$file differs from upstream"
  done
}

Given_ValidLock_When_Syncing_Then_CopiesNoUnlistedFile() {
  run_sync
  expect_status 0
  [[ ! -e "$ROOT/repo/.keystone/licenses/README.md" ]] || fail "an unlisted file was copied"
  local files
  files="$(cd "$ROOT/repo/.keystone" && find . -type f | LC_ALL=C sort | tr '\n' ' ')"
  [[ "$files" == "./LICENSE ./UPSTREAM.md ./licenses/allow-list.txt ./licenses/spdx-ids.txt ./scripts/check-license-list.sh " ]] \
    || fail "unexpected files: $files"
}

Given_ValidLock_When_Syncing_Then_WritesTheNoticeWithThePin() {
  run_sync
  expect_status 0
  local notice="$ROOT/repo/.keystone/UPSTREAM.md"
  grep -qF "| Commit | $(code "$MAIN_SHA") |" "$notice" || fail "the notice misses the commit"
  grep -qF "| Branch | $(code main) |" "$notice" || fail "the notice misses the branch"
  grep -qF "| licence-list | [$(code scripts/check-license-list.sh)](scripts/check-license-list.sh) |" "$notice" \
    || fail "the notice misses a file"
}

Given_ValidLock_When_Syncing_Then_WritesScriptsWithoutTheExecutableBit() {
  run_sync
  expect_status 0
  [[ ! -x "$ROOT/repo/.keystone/scripts/check-license-list.sh" ]] \
    || fail "the vendored script is executable"
}

Given_StaleFileInKeystoneDir_When_Syncing_Then_RemovesIt() {
  synced
  echo "stale" > "$ROOT/repo/.keystone/stale.txt"
  run_sync
  expect_status 0
  [[ ! -e "$ROOT/repo/.keystone/stale.txt" ]] || fail "the stale file is still there"
}

Given_NewerCommitOnMain_When_Syncing_Then_StaysOnThePinnedCommit() {
  printf 'any Apache-2.0\n' > "$UPSTREAM/licenses/allow-list.txt"
  ugit commit -q -am "second"
  run_sync
  expect_status 0
  grep -qxF 'any MIT' "$ROOT/repo/.keystone/licenses/allow-list.txt" \
    || fail "the copy isn't from the pinned commit"
}

Given_TagPointingAtTheSha_When_Syncing_Then_Succeeds() {
  ugit tag -a v1.0.0 -m "v1.0.0"
  edit_lock '.tools[0] |= ({name, repository, tag: "v1.0.0", sha, license, files})'
  run_sync
  expect_status 0
  expect_output "escendit/keystone@v1.0.0"
  grep -qF "| Tag | $(code v1.0.0) |" "$ROOT/repo/.keystone/UPSTREAM.md" || fail "the notice misses the tag"
}

Given_TagPointingElsewhere_When_Syncing_Then_FailsAndChangesNothing() {
  printf 'any Apache-2.0\n' > "$UPSTREAM/licenses/allow-list.txt"
  ugit commit -q -am "second"
  ugit tag v2.0.0
  edit_lock '.tools[0] |= ({name, repository, tag: "v2.0.0", sha, license, files})'
  run_sync
  expect_status 1
  expect_output "does not point at $MAIN_SHA"
  expect_no_keystone_dir
}

Given_ShaOnlyOnAnotherBranch_When_Syncing_Then_FailsAndChangesNothing() {
  ugit checkout -q -b side
  printf 'any GPL-3.0-only\n' > "$UPSTREAM/licenses/allow-list.txt"
  ugit commit -q -am "side"
  local side_sha
  side_sha="$(ugit rev-parse HEAD)"
  ugit checkout -q main
  write_lock "$side_sha"
  run_sync
  expect_status 1
  expect_output "is not reachable from branch main"
  expect_no_keystone_dir
}

Given_ListedFileMissingUpstream_When_Syncing_Then_FailsAndKeepsTheOldCopy() {
  synced
  edit_lock '.tools[0].files += ["licenses/missing.txt"]'
  run_sync
  expect_status 1
  expect_output "licenses/missing.txt not found"
  [[ -f "$ROOT/repo/.keystone/licenses/allow-list.txt" ]] || fail "the old copy was removed"
}

Given_ListedFileIsASymlinkUpstream_When_Syncing_Then_Fails() {
  ln -s ../../etc/passwd "$UPSTREAM/licenses/link.txt"
  ugit add licenses/link.txt
  ugit commit -q -m "link"
  write_lock "$(ugit rev-parse HEAD)"
  edit_lock '.tools[0].files += ["licenses/link.txt"]'
  run_sync
  expect_status 1
  expect_output "is not a regular file"
  expect_no_keystone_dir
}

Given_ListedPathIsADirectoryUpstream_When_Syncing_Then_Fails() {
  edit_lock '.tools[0].files += ["licenses"]'
  run_sync
  expect_status 1
  expect_output "is not a regular file"
}

Given_UpstreamLicenseNoLongerApache_When_Syncing_Then_Fails() {
  printf 'MIT License\n' > "$UPSTREAM/LICENSE"
  ugit commit -q -am "relicense"
  write_lock "$(ugit rev-parse HEAD)"
  run_sync
  expect_status 1
  expect_output "is no longer Apache-2.0"
  expect_no_keystone_dir
}

Given_UnreachableRemote_When_Syncing_Then_Fails() {
  export GIT_CONFIG_VALUE_0="https://example.invalid/unused.git"
  run_sync
  expect_status 1
  expect_output "could not fetch branch main of escendit/keystone"
}

# --- Check -------------------------------------------------------------------

Given_SyncedTree_When_Checking_Then_Succeeds() {
  synced
  run_sync --check
  expect_status 0
  expect_output "ok: .keystone matches escendit/keystone@main ($MAIN_SHA)"
}

Given_SyncedTree_When_Checking_Then_ChangesNothing() {
  synced
  local before after
  before="$(cd "$ROOT/repo" && find . -print0 | sort -z | xargs -0 ls -ld --time-style=+%s)"
  run_sync --check
  after="$(cd "$ROOT/repo" && find . -print0 | sort -z | xargs -0 ls -ld --time-style=+%s)"
  [[ "$before" == "$after" ]] || fail "--check changed the tree"
}

Given_EditedCopy_When_Checking_Then_ReportsDrift() {
  synced
  echo "any GPL-3.0-only" >> "$ROOT/repo/.keystone/licenses/allow-list.txt"
  run_sync --check
  expect_status 1
  expect_output "error: .keystone differs from escendit/keystone@$MAIN_SHA"
  expect_output "GPL-3.0-only"
  expect_output "Run scripts/sync-keystone.sh and commit the result."
}

Given_ExtraFileInKeystoneDir_When_Checking_Then_ReportsDrift() {
  synced
  echo "extra" > "$ROOT/repo/.keystone/licenses/extra.txt"
  run_sync --check
  expect_status 1
  expect_output "Only in .keystone/licenses: extra.txt"
}

Given_DeletedCopy_When_Checking_Then_ReportsDrift() {
  synced
  rm "$ROOT/repo/.keystone/licenses/spdx-ids.txt"
  run_sync --check
  expect_status 1
  expect_output "spdx-ids.txt"
}

Given_EditedNotice_When_Checking_Then_ReportsDrift() {
  synced
  echo "edited" >> "$ROOT/repo/.keystone/UPSTREAM.md"
  run_sync --check
  expect_status 1
  expect_output "differs from escendit/keystone"
}

Given_PinBumpedWithoutSync_When_Checking_Then_ReportsDrift() {
  synced
  printf 'any Apache-2.0\n' > "$UPSTREAM/licenses/allow-list.txt"
  ugit commit -q -am "second"
  write_lock "$(ugit rev-parse HEAD)"
  run_sync --check
  expect_status 1
  expect_output "differs from escendit/keystone"
}

Given_NoKeystoneDir_When_Checking_Then_Fails() {
  run_sync --check
  expect_status 1
  expect_output "error: .keystone is missing"
}

# --- Lock validation (before any fetch) --------------------------------------

Given_NoLockFile_When_Syncing_Then_Fails() {
  rm "$ROOT/repo/keystone.lock.json"
  run_sync
  expect_status 2
  expect_output "lock file not found: keystone.lock.json"
}

Given_EmptyToolsArray_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools = []'
  run_sync
  expect_status 2
  expect_output "non-empty \"tools\" array"
}

Given_ShortSha_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].sha = "b74aa5d"'
  run_sync
  expect_status 2
  expect_output "invalid sha"
}

Given_UppercaseSha_When_Syncing_Then_RejectsLock() {
  edit_lock ".tools[0].sha = \"$(tr 'a-f' 'A-F' <<< "$MAIN_SHA")\""
  run_sync
  expect_status 2
  expect_output "invalid sha"
}

Given_OtherRepository_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].repository = "someone/keystone"'
  run_sync
  expect_status 2
  expect_output "isn't escendit/keystone"
}

Given_TagAndRef_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].tag = "v1.0.0"'
  run_sync
  expect_status 2
  expect_output "needs exactly one of \"tag\" and \"ref\""
}

Given_NoPin_When_Syncing_Then_RejectsLock() {
  edit_lock 'del(.tools[0].ref)'
  run_sync
  expect_status 2
  expect_output "needs exactly one of \"tag\" and \"ref\""
}

Given_RefStartingWithADash_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].ref = "--upload-pack=x"'
  run_sync
  expect_status 2
  expect_output "invalid ref"
}

Given_OtherLicense_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].license = "MIT"'
  run_sync
  expect_status 2
  expect_output "unsupported license 'MIT'"
}

Given_InvalidName_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].name = "Licence List"'
  run_sync
  expect_status 2
  expect_output "invalid name"
}

Given_NoFiles_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].files = []'
  run_sync
  expect_status 2
  expect_output "\"files\" must be a non-empty array"
}

Given_PathTraversal_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].files += ["../outside.txt"]'
  run_sync
  expect_status 2
  expect_output "invalid file path '../outside.txt'"
}

Given_AbsolutePath_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].files += ["/etc/passwd"]'
  run_sync
  expect_status 2
  expect_output "invalid file path"
}

Given_GeneratedFileListed_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools[0].files += ["UPSTREAM.md"]'
  run_sync
  expect_status 2
  expect_output "written by the sync script"
}

Given_FileListedTwice_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools += [.tools[0] | .name = "other" | .files = ["licenses/spdx-ids.txt"]]'
  run_sync
  expect_status 2
  expect_output "licenses/spdx-ids.txt is already listed by licence-list"
}

Given_DuplicateName_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools += [.tools[0] | .files = ["licenses/README.md"]]'
  run_sync
  expect_status 2
  expect_output "duplicate name 'licence-list'"
}

Given_EntriesPinningDifferentCommits_When_Syncing_Then_RejectsLock() {
  edit_lock '.tools += [.tools[0] | .name = "other" | .files = ["licenses/README.md"] | .sha = "0000000000000000000000000000000000000000"]'
  run_sync
  expect_status 2
  expect_output "every entry pins the same keystone commit"
}

Given_SecondTool_When_Syncing_Then_CopiesItsFilesToo() {
  edit_lock '.tools += [.tools[0] | .name = "readme" | .files = ["licenses/README.md"]]'
  run_sync
  expect_status 0
  cmp -s "$UPSTREAM/licenses/README.md" "$ROOT/repo/.keystone/licenses/README.md" \
    || fail "the second tool's file wasn't copied"
  grep -qF "| readme | [$(code licenses/README.md)](licenses/README.md) |" "$ROOT/repo/.keystone/UPSTREAM.md" \
    || fail "the notice misses the second tool"
}

# --- Usage -------------------------------------------------------------------

Given_HelpOption_When_Running_Then_PrintsUsage() {
  run_sync --help
  expect_status 0
  expect_output "Usage: scripts/sync-keystone.sh [--check]"
}

Given_UnknownOption_When_Running_Then_PrintsUsage() {
  run_sync --force
  expect_status 2
  expect_output "Usage:"
}

Given_TwoArguments_When_Running_Then_PrintsUsage() {
  run_sync --check --check
  expect_status 2
  expect_output "Usage:"
}

tests=(
  Given_ValidLock_When_Syncing_Then_CopiesTheListedFilesUnchanged
  Given_ValidLock_When_Syncing_Then_CopiesNoUnlistedFile
  Given_ValidLock_When_Syncing_Then_WritesTheNoticeWithThePin
  Given_ValidLock_When_Syncing_Then_WritesScriptsWithoutTheExecutableBit
  Given_StaleFileInKeystoneDir_When_Syncing_Then_RemovesIt
  Given_NewerCommitOnMain_When_Syncing_Then_StaysOnThePinnedCommit
  Given_TagPointingAtTheSha_When_Syncing_Then_Succeeds
  Given_TagPointingElsewhere_When_Syncing_Then_FailsAndChangesNothing
  Given_ShaOnlyOnAnotherBranch_When_Syncing_Then_FailsAndChangesNothing
  Given_ListedFileMissingUpstream_When_Syncing_Then_FailsAndKeepsTheOldCopy
  Given_ListedFileIsASymlinkUpstream_When_Syncing_Then_Fails
  Given_ListedPathIsADirectoryUpstream_When_Syncing_Then_Fails
  Given_UpstreamLicenseNoLongerApache_When_Syncing_Then_Fails
  Given_UnreachableRemote_When_Syncing_Then_Fails
  Given_SyncedTree_When_Checking_Then_Succeeds
  Given_SyncedTree_When_Checking_Then_ChangesNothing
  Given_EditedCopy_When_Checking_Then_ReportsDrift
  Given_ExtraFileInKeystoneDir_When_Checking_Then_ReportsDrift
  Given_DeletedCopy_When_Checking_Then_ReportsDrift
  Given_EditedNotice_When_Checking_Then_ReportsDrift
  Given_PinBumpedWithoutSync_When_Checking_Then_ReportsDrift
  Given_NoKeystoneDir_When_Checking_Then_Fails
  Given_NoLockFile_When_Syncing_Then_Fails
  Given_EmptyToolsArray_When_Syncing_Then_RejectsLock
  Given_ShortSha_When_Syncing_Then_RejectsLock
  Given_UppercaseSha_When_Syncing_Then_RejectsLock
  Given_OtherRepository_When_Syncing_Then_RejectsLock
  Given_TagAndRef_When_Syncing_Then_RejectsLock
  Given_NoPin_When_Syncing_Then_RejectsLock
  Given_RefStartingWithADash_When_Syncing_Then_RejectsLock
  Given_OtherLicense_When_Syncing_Then_RejectsLock
  Given_InvalidName_When_Syncing_Then_RejectsLock
  Given_NoFiles_When_Syncing_Then_RejectsLock
  Given_PathTraversal_When_Syncing_Then_RejectsLock
  Given_AbsolutePath_When_Syncing_Then_RejectsLock
  Given_GeneratedFileListed_When_Syncing_Then_RejectsLock
  Given_FileListedTwice_When_Syncing_Then_RejectsLock
  Given_DuplicateName_When_Syncing_Then_RejectsLock
  Given_EntriesPinningDifferentCommits_When_Syncing_Then_RejectsLock
  Given_SecondTool_When_Syncing_Then_CopiesItsFilesToo
  Given_HelpOption_When_Running_Then_PrintsUsage
  Given_UnknownOption_When_Running_Then_PrintsUsage
  Given_TwoArguments_When_Running_Then_PrintsUsage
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
