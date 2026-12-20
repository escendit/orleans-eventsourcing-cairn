#!/usr/bin/env bash
# Vendors the files that keystone.lock.json takes from escendit/keystone into .keystone/.
#
# escendit/keystone holds the tools every Escendit repository shares, such as the
# licence allow-list and its check (see escendit/platform,
# docs/decisions/0010-licence-allow-list-in-keystone.md). Each entry in the lock
# file is one tool: the keystone commit it is pinned to, and the files it needs.
# The files keep their keystone paths under .keystone/, so a tool that reads a
# file next to its own directory finds it there too.
#
# An entry pins a commit SHA either to a tag ("tag": the tag must point at the SHA)
# or to a branch ("ref": the SHA must be reachable from the branch). Every entry
# pins the same keystone commit, so the vendored files always come from one tree.
#
# The script
#   1. validates every field before any network access,
#   2. fetches keystone with git and checks the SHA against the tag or branch,
#   3. copies each listed file (regular files only) and keystone's LICENSE,
#   4. writes a generated .keystone/UPSTREAM.md.
#
# Fetched content is only copied, never executed. The vendored scripts are written
# without the executable bit: run them with bash.
#
# Requires: bash, git, jq, diff.
set -euo pipefail
export LC_ALL=C

usage() {
  cat << 'EOF'
Usage: scripts/sync-keystone.sh [--check]

Copies the files listed in keystone.lock.json from escendit/keystone, at the
pinned commit, to .keystone/, and writes .keystone/UPSTREAM.md.

Options:
  --check     Sync into a temporary directory and compare it with the committed
              .keystone/. Exits 1 if they differ. Changes nothing.
  -h, --help  Show this help.

Exit status: 0 success, 1 drift or verification failure, 2 usage or lock error.
EOF
}

die() {
  local code="$1"
  shift
  echo "error: $*" >&2
  exit "$code"
}

mode="sync"
case "${1-}" in
  "") ;;
  --check) mode="check" ;;
  -h | --help)
    usage
    exit 0
    ;;
  *)
    usage >&2
    exit 2
    ;;
esac
[[ $# -le 1 ]] || {
  usage >&2
  exit 2
}

for tool in git jq diff; do
  command -v "$tool" > /dev/null || die 2 "required tool not found: $tool"
done

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LOCK="$ROOT/keystone.lock.json"
LOCK_REL="keystone.lock.json"
DEST="$ROOT/.keystone"
DEST_REL=".keystone"
REPOSITORY="escendit/keystone"
LICENSE_ID="Apache-2.0"

[[ -f "$LOCK" ]] || die 2 "lock file not found: $LOCK_REL"
jq -e '.tools | type == "array" and length > 0 and all(type == "object")' "$LOCK" > /dev/null 2>&1 \
  || die 2 "$LOCK_REL must be JSON with a non-empty \"tools\" array of objects"

WORK="$(mktemp -d)"
STAGE=""
cleanup() {
  rm -rf "$WORK"
  if [[ -n "$STAGE" ]]; then rm -rf "$STAGE"; fi
}
trap cleanup EXIT

# Reads string field $2 of lock entry $1, or "" when it is missing or not a string.
field() {
  jq -r --argjson i "$1" --arg f "$2" '.tools[$i][$f] | if type == "string" then . else "" end' "$LOCK"
}

# Succeeds when lock entry $1 has field $2, whatever its value.
has_field() {
  jq -e --argjson i "$1" --arg f "$2" '.tools[$i] | has($f)' "$LOCK" > /dev/null
}

# Succeeds when $1 is a relative path of safe segments, none of them "." or "..".
is_safe_relative_path() {
  local p="$1" segment
  local -a segments
  [[ "$p" =~ ^[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)*$ ]] || return 1
  IFS='/' read -r -a segments <<< "$p"
  for segment in "${segments[@]}"; do
    [[ "$segment" != "." && "$segment" != ".." ]] || return 1
  done
}

# Succeeds when $1 is a safe tag or branch name.
is_safe_ref() {
  [[ "$1" =~ ^[A-Za-z0-9][A-Za-z0-9._/-]*$ && "$1" != *..* && "$1" != */ && "$1" != *//* ]]
}

# Succeeds when $1 is one of the remaining arguments.
contains() {
  local needle="$1" item
  shift
  for item in "$@"; do
    [[ "$item" != "$needle" ]] || return 0
  done
  return 1
}

count="$(jq '.tools | length' "$LOCK")"
names=()
all_files=()
all_file_owners=()
pin_type=""
pin=""
sha=""

# Pass 1: validate everything before touching the network or the working tree.
for ((i = 0; i < count; i++)); do
  name="$(field "$i" name)"
  repository="$(field "$i" repository)"
  entry_sha="$(field "$i" sha)"
  license="$(field "$i" license)"
  where="$LOCK_REL entry $i"

  [[ "$name" =~ ^[a-z0-9][a-z0-9-]*$ ]] || die 2 "$where: invalid name '$name'"
  ! contains "$name" "${names[@]+"${names[@]}"}" || die 2 "$where: duplicate name '$name'"
  [[ "$repository" == "$REPOSITORY" ]] \
    || die 2 "$where: repository '$repository' isn't $REPOSITORY; $DEST_REL only holds keystone files"
  if has_field "$i" tag && ! has_field "$i" ref; then
    entry_pin_type="tag"
  elif has_field "$i" ref && ! has_field "$i" tag; then
    entry_pin_type="ref"
  else
    die 2 "$where: needs exactly one of \"tag\" and \"ref\""
  fi
  entry_pin="$(field "$i" "$entry_pin_type")"
  is_safe_ref "$entry_pin" || die 2 "$where: invalid $entry_pin_type '$entry_pin'"
  [[ "$entry_sha" =~ ^[0-9a-f]{40}$ ]] \
    || die 2 "$where: invalid sha '$entry_sha' (expected 40 lowercase hex characters)"
  [[ "$license" == "$LICENSE_ID" ]] \
    || die 2 "$where: unsupported license '$license' (keystone is $LICENSE_ID)"
  if [[ "$i" -eq 0 ]]; then
    pin_type="$entry_pin_type"
    pin="$entry_pin"
    sha="$entry_sha"
  elif [[ "$entry_pin_type" != "$pin_type" || "$entry_pin" != "$pin" || "$entry_sha" != "$sha" ]]; then
    die 2 "$where: pins $entry_pin_type '$entry_pin' at $entry_sha, but entry 0 pins $pin_type '$pin' at $sha; every entry pins the same keystone commit"
  fi

  jq -e --argjson i "$i" '.tools[$i].files | type == "array" and length > 0 and all(type == "string")' \
    "$LOCK" > /dev/null || die 2 "$where: \"files\" must be a non-empty array of paths"
  while IFS= read -r file; do
    is_safe_relative_path "$file" || die 2 "$where: invalid file path '$file'"
    [[ "$file" != "LICENSE" && "$file" != "UPSTREAM.md" ]] \
      || die 2 "$where: $file is written by the sync script, don't list it"
    for ((j = 0; j < ${#all_files[@]}; j++)); do
      [[ "${all_files[$j]}" != "$file" ]] \
        || die 2 "$where: $file is already listed by ${all_file_owners[$j]}"
    done
    all_files+=("$file")
    all_file_owners+=("$name")
  done < <(jq -r --argjson i "$i" '.tools[$i].files[]' "$LOCK")

  names+=("$name")
done

# Fetches keystone into a scratch repository and checks the pinned commit against
# its tag or branch. Sets GIT_DIR_KEYSTONE.
fetch_keystone() {
  local git_dir="$WORK/keystone.git" actual
  git init -q --bare "$git_dir"
  git -C "$git_dir" remote add origin "https://github.com/$REPOSITORY.git"
  if [[ "$pin_type" == "tag" ]]; then
    GIT_TERMINAL_PROMPT=0 git -C "$git_dir" fetch -q --no-tags origin \
      "+refs/tags/$pin:refs/tags/$pin" \
      || die 1 "could not fetch tag $pin of $REPOSITORY"
    actual="$(git -C "$git_dir" rev-parse --verify -q "refs/tags/$pin^{commit}")" \
      || die 1 "tag $pin of $REPOSITORY doesn't point at a commit"
    [[ "$actual" == "$sha" ]] \
      || die 1 "tag $pin of $REPOSITORY does not point at $sha (it points at $actual); update $LOCK_REL"
  else
    GIT_TERMINAL_PROMPT=0 git -C "$git_dir" fetch -q --no-tags origin \
      "+refs/heads/$pin:refs/remotes/origin/$pin" \
      || die 1 "could not fetch branch $pin of $REPOSITORY"
    if ! git -C "$git_dir" cat-file -e "$sha^{commit}" 2> /dev/null \
      || ! git -C "$git_dir" merge-base --is-ancestor "$sha" "refs/remotes/origin/$pin"; then
      die 1 "commit $sha is not reachable from branch $pin of $REPOSITORY; update $LOCK_REL"
    fi
  fi
  GIT_DIR_KEYSTONE="$git_dir"
}

# Copies file $1 of the pinned commit to $2. Only regular files are copied.
copy_file() {
  local path="$1" out="$2" entry mode type object
  entry="$(git -C "$GIT_DIR_KEYSTONE" ls-tree "$sha" -- "$path")"
  [[ -n "$entry" ]] || die 1 "$path not found in $REPOSITORY@$sha"
  read -r mode type object _ <<< "$entry"
  [[ "$type" == "blob" && ("$mode" == "100644" || "$mode" == "100755") ]] \
    || die 1 "$path in $REPOSITORY@$sha is not a regular file (mode $mode, type $type)"
  mkdir -p "$(dirname "$out")"
  git -C "$GIT_DIR_KEYSTONE" cat-file blob "$object" > "$out"
  chmod 0644 "$out"
}

# Writes the generated UPSTREAM.md to $1.
write_notice() {
  local out="$1" pin_label="Tag" i file
  if [[ "$pin_type" == "ref" ]]; then pin_label="Branch"; fi
  {
    echo "# Vendored from escendit/keystone"
    echo
    echo "Do not edit the files in this directory. They are unchanged copies of files in"
    echo "[\`$REPOSITORY\`](https://github.com/$REPOSITORY), and \`scripts/sync-keystone.sh --check\`"
    echo "fails in CI when they drift. To update, change \`$LOCK_REL\` and run"
    echo "\`scripts/sync-keystone.sh\`. This file is generated."
    echo
    echo "Change a file in keystone first, then bump the pin here. Run the vendored scripts with"
    echo "\`bash\`: they're copied without the executable bit."
    echo
    echo "| Field | Value |"
    echo "|---|---|"
    echo "| Repository | https://github.com/$REPOSITORY |"
    echo "| $pin_label | \`$pin\` |"
    echo "| Commit | \`$sha\` |"
    echo "| Source | https://github.com/$REPOSITORY/tree/$sha |"
    echo "| License | $LICENSE_ID, in \`LICENSE\` |"
    echo
    echo "## Files"
    echo
    echo "| Tool | File |"
    echo "|---|---|"
    for ((i = 0; i < ${#all_files[@]}; i++)); do
      file="${all_files[$i]}"
      echo "| ${all_file_owners[$i]} | [\`$file\`]($file) |"
    done
  } > "$out"
}

# Stages every listed file, keystone's LICENSE, and the notice into directory $1.
stage() {
  local dest="$1" file first_lines
  mkdir -p "$dest"
  fetch_keystone
  copy_file LICENSE "$dest/LICENSE"
  first_lines="$(sed -n '1,3p' "$dest/LICENSE")"
  [[ "$first_lines" == *"Apache License"* && "$first_lines" == *"Version 2.0"* ]] \
    || die 1 "LICENSE of $REPOSITORY@$sha is no longer $LICENSE_ID; review before vendoring"
  for file in "${all_files[@]}"; do
    copy_file "$file" "$dest/$file"
  done
  write_notice "$dest/UPSTREAM.md"
}

if [[ "$mode" == "check" ]]; then
  stage "$WORK/expected"
  if [[ ! -d "$DEST" ]]; then
    echo "error: $DEST_REL is missing" >&2
    echo "Run scripts/sync-keystone.sh and commit the result." >&2
    exit 1
  fi
  if ! diff -r "$WORK/expected" "$DEST" > "$WORK/drift.diff" 2>&1; then
    echo "error: $DEST_REL differs from $REPOSITORY@$sha" >&2
    sed -e "s|$WORK/expected|$REPOSITORY@${sha:0:12}|g" -e "s|$ROOT/||g" "$WORK/drift.diff" \
      | sed -n '1,40p' >&2
    echo "Run scripts/sync-keystone.sh and commit the result." >&2
    exit 1
  fi
  echo "ok: $DEST_REL matches $REPOSITORY@$pin ($sha)"
  exit 0
fi

# Sync: stage first, so a failure leaves the working tree untouched.
STAGE="$(mktemp -d "$ROOT/.keystone.sync.XXXXXX")"
stage "$STAGE/keystone"
rm -rf "${DEST:?}"
mv "$STAGE/keystone" "$DEST"
echo "synced: $DEST_REL <- $REPOSITORY@$pin ($sha)"
