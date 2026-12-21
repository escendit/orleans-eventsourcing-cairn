#!/usr/bin/env bash
# Checks that the repository holds no term from the deny-list, so that it never
# describes a particular deployment: no host names, organization names, or
# customer names (AGENTS.md -> Project).
#
# The deny-list isn't in the repository, so that the list itself doesn't publish
# what it guards. CI reads it from the DENY_LIST Actions secret, which GitHub
# masks in the logs; locally, pass a file with --list. One term per line;
# surrounding whitespace, blank lines, and lines starting with # are ignored.
# Terms match as fixed strings, ignoring case.
#
# The check covers:
#   - the content of every tracked text file in the working tree;
#   - the path of every tracked file;
#   - with --range, the message of every commit in the range.
#
# Output never contains a term or a matching line, only where it was found
# (path:line, a path, or a commit), because CI logs are public; a term in a
# printed path is replaced by [redacted]. An empty or missing deny-list fails
# the check: a check with nothing to look for passes everything.
#
# See docs/agents/build.md -> Shell scripts for the conventions this follows,
# and docs/agents/security.md -> Deployment details for the deny-list.
#
# Requires: bash, git, grep, sed, awk.
set -euo pipefail
export LC_ALL=C

usage() {
  cat << 'EOF'
Usage: scripts/check-deny-list.sh [--list <file>] [--range <revision-range>]

Fails when a tracked file's content or path, or a commit message in the range,
contains a term from the deny-list. Matches are reported as locations only.

Options:
  --list <file>             Read the deny-list from <file>. Without it, the list
                            is read from the DENY_LIST environment variable.
  --range <revision-range>  Also check the messages of the commits in the range
                            (for example, base..head).
  -h, --help                Show this help.

Exit status: 0 no term found, 1 a term found or no deny-list, 2 usage error.
EOF
}

usage_error() {
  local message="$1"
  echo "error: $message" >&2
  usage >&2
  exit 2
}

list_file=""
range=""
while [[ $# -gt 0 ]]; do
  case "$1" in
    --list)
      [[ $# -ge 2 ]] || usage_error "--list needs a file"
      list_file="$2"
      shift 2
      ;;
    --range)
      [[ $# -ge 2 && -n "$2" ]] || usage_error "--range needs a revision range"
      range="$2"
      shift 2
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    *)
      usage_error "unknown argument: $1"
      ;;
  esac
done

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT
readonly TERMS="$WORK/terms"

# Writes the cleaned deny-list to $TERMS: carriage returns and surrounding
# whitespace dropped, blank lines and comments removed. An empty line would
# match everything, so none may remain.
if [[ -n "$list_file" ]]; then
  [[ -f "$list_file" ]] || usage_error "no such file: $list_file"
  cat -- "$list_file" > "$WORK/raw"
else
  printf '%s\n' "${DENY_LIST-}" > "$WORK/raw"
fi
sed -e 's/\r$//' -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//' "$WORK/raw" \
  | grep -v -e '^$' -e '^#' > "$TERMS" || true

if [[ ! -s "$TERMS" ]]; then
  echo "error: the deny-list is empty: set DENY_LIST or pass --list" >&2
  exit 1
fi

# Prints path $1 with every deny-listed term in it replaced by [redacted], so
# that a path never publishes a term either.
redact() {
  local path="$1"
  # Through the environment, not -v, which would expand backslashes.
  REDACT_PATH="$path" awk '
    BEGIN { path = ENVIRON["REDACT_PATH"] }
    { terms[NR] = tolower($0) }
    END {
      for (i = 1; i in terms; i++) {
        out = ""
        rest = path
        while ((at = index(tolower(rest), terms[i])) > 0) {
          out = out substr(rest, 1, at - 1) "[redacted]"
          rest = substr(rest, at + length(terms[i]))
        }
        path = out rest
      }
      print path
    }
  ' "$TERMS"
}

found=0

# Content of tracked text files. `git grep -z` prints path NUL line NUL text;
# only the path and the line number are kept.
status=0
git -C "$ROOT" grep -z -n -I -i -F -f "$TERMS" > "$WORK/content" || status=$?
case "$status" in
  0)
    while IFS= read -r -d '' path && IFS= read -r -d '' line && IFS= read -r _; do
      echo "error: $(redact "$path"):$line: contains a deny-listed term" >&2
      found=$((found + 1))
    done < "$WORK/content"
    ;;
  1) ;;
  *)
    echo "error: git grep failed with exit status $status" >&2
    exit 1
    ;;
esac

# Paths of tracked files.
git -C "$ROOT" ls-files -z > "$WORK/paths"
while IFS= read -r -d '' path; do
  echo "error: $(redact "$path"): its path contains a deny-listed term" >&2
  found=$((found + 1))
done < <(grep -z -i -F -f "$TERMS" "$WORK/paths" || true)

# Commit messages in the range.
if [[ -n "$range" ]]; then
  if ! git -C "$ROOT" rev-list --end-of-options "$range" -- > "$WORK/commits" 2> /dev/null; then
    usage_error "not a valid revision range: $range"
  fi
  while IFS= read -r commit; do
    # Through a file, not a pipe: `grep -q` stops reading at the first match,
    # and with pipefail the writer's SIGPIPE would turn a match into a miss.
    git -C "$ROOT" log -1 --format=%B "$commit" > "$WORK/message"
    if grep -q -i -F -f "$TERMS" "$WORK/message"; then
      echo "error: commit ${commit:0:12}: its message contains a deny-listed term" >&2
      found=$((found + 1))
    fi
  done < "$WORK/commits"
fi

if [[ "$found" -gt 0 ]]; then
  echo "$found deny-listed term(s) found. Replace them with neutral names (AGENTS.md -> Project)." >&2
  exit 1
fi

echo "ok: no deny-listed term found ($(wc -l < "$TERMS" | tr -d '[:space:]') terms checked)"
