#!/usr/bin/env bash
# Checks that the agent guidance an agent loads at once fits in 32,768 bytes.
#
# Agents such as Codex read AGENTS.md at the repository root, then every nested
# AGENTS.md on the way down to the directory they work in, and stop reading at
# 32 KiB (Codex's project_doc_max_bytes default). Guidance past the limit is
# dropped without a word. So for every AGENTS.md in the repository, this script
# adds up its size and the sizes of the AGENTS.md files in each directory above
# it, up to the root, and fails when a chain is over the limit. Siblings are
# never loaded together, so they don't add up.
#
# The details live in docs/agents/*.md, which agents read on demand and which
# don't count. CLAUDE.md is a symlink to AGENTS.md, so it isn't counted twice.
# See docs/agents/build.md -> Shell scripts for the conventions this follows.
#
# Requires: bash, find, wc.
set -euo pipefail
export LC_ALL=C

readonly LIMIT=32768
readonly AGENTS_MD="AGENTS.md"
readonly SEPARATOR=" + "

usage() {
  cat << 'EOF'
Usage: scripts/check-agents-md-size.sh

Checks that AGENTS.md at the repository root, plus the nested AGENTS.md files
on the way to any directory, fit in 32,768 bytes.

Options:
  -h, --help  Show this help.

Exit status: 0 within the limit, 1 over the limit, 2 usage error.
EOF
}

case "${1-}" in
  "") ;;
  -h | --help)
    usage
    exit 0
    ;;
  *)
    usage >&2
    exit 2
    ;;
esac

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if [[ ! -f "$ROOT/$AGENTS_MD" ]]; then
  echo "error: no $AGENTS_MD at the repository root" >&2
  exit 1
fi

# Prints the size of file $1 in bytes.
size_of() {
  local file="$1"
  wc -c < "$file" | tr -d '[:space:]'
}

# Prints the AGENTS.md files from the root down to directory $1 (relative to the
# root, "." for the root itself), one relative path per line, root first.
chain_of() {
  local dir="$1" path="" part
  echo "$AGENTS_MD"
  [[ "$dir" == "." ]] && return 0
  local -a parts
  IFS=/ read -r -a parts <<< "$dir"
  for part in "${parts[@]}"; do
    path="${path:+$path/}$part"
    if [[ -f "$ROOT/$path/$AGENTS_MD" ]]; then
      echo "$path/$AGENTS_MD"
    fi
  done
}

status=0
while IFS= read -r -d '' file; do
  rel="${file#"$ROOT/"}"
  dir="$(dirname "$rel")"
  total=0
  names=""
  details=""
  while IFS= read -r member; do
    bytes="$(size_of "$ROOT/$member")"
    total=$((total + bytes))
    names="${names:+$names$SEPARATOR}$member"
    details+="  $bytes $member"$'\n'
  done < <(chain_of "$dir")

  if [[ "$total" -gt "$LIMIT" ]]; then
    echo "error: $names: $total bytes, over the limit of $LIMIT" >&2
    printf '%s' "$details" >&2
    status=1
  else
    echo "ok: $names ($total bytes)"
  fi
done < <(find "$ROOT" -name .git -prune -o -type f -name "$AGENTS_MD" -print0 | sort -z)

exit "$status"
