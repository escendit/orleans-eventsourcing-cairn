#!/usr/bin/env bash
# Checks a commit message or PR title against the Conventional Commits rules in
# docs/agents/git.md -> Commit messages.
#
# Only the header (the first non-comment, non-empty line) is checked. The body
# and footers are free-form.
#
# Works as a git commit-msg hook: git passes the message file as $1. The
# pre-commit commit-msg stage in .pre-commit-config.yaml runs it that way.
#
# Ported from escendit/orleans-streaming-nats (scripts/check-commit-message.sh @ 79a853a).
# Scopes are free-form here: any single lower-case scope passes.
#
# Requires: bash.
set -euo pipefail

# Keep this list in sync with the Type table in docs/agents/git.md -> Commit messages.
# scripts/tests/check-commit-message.test.sh fails if they drift.
TYPES=(feat fix refactor perf style test docs build ci chore revert)
# One lower-case kebab-case scope: ASCII letters, digits, single hyphens;
# starts with a letter. Free-form, so there is no list of allowed scopes.
# Spelled out instead of [a-z], which follows the locale's collation order.
LOWER='abcdefghijklmnopqrstuvwxyz'
DIGIT='0123456789'
SCOPE_PATTERN="^[$LOWER][$LOWER$DIGIT]*(-[$LOWER$DIGIT]+)*\$"
MAX_HEADER_LENGTH=72

usage() {
  cat <<'EOF'
Usage: scripts/check-commit-message.sh [--strict] [--no-length-limit]
                                        (<message-file> | --title <text>)
       scripts/check-commit-message.sh --list

Checks the header of a commit message (or a PR title) against the
Conventional Commits rules in docs/agents/git.md -> Commit messages:

  <type>(<scope>)!: <summary>

The scope is optional and free-form: one lower-case scope made of letters,
digits and hyphens, e.g. feat(journal): or fix(upcaster-chain):.

Options:
  --title <text>  Check <text> as a single header line, e.g. a PR title.
  --strict        Also reject autosquash headers (fixup!, squash!, amend!).
                  CI uses this, because a merge would put them on main.
  --no-length-limit
                  Skip the 72-character header limit; every other rule still
                  applies. CI passes it only for PRs opened by Renovate
                  (see docs/agents/git.md -> Commit messages).
  --list          Print the allowed types, one per line.
  -h, --help      Show this help.

As a git commit-msg hook (optional, CI is the gate):
  pre-commit install    # installs the pre-commit and commit-msg hooks

Exit status: 0 valid, 1 invalid message, 2 usage error.
EOF
}

usage_error() {
  echo "error: $1" >&2
  usage >&2
  exit 2
}

invalid() {
  echo "invalid commit header: $1" >&2
  printf '  header: %s\n' "$HEADER" >&2
  echo "  expected: <type>(<scope>)!: <summary>, see docs/agents/git.md -> Commit messages" >&2
  exit 1
}

join() {
  local IFS=,
  local joined="$*"
  echo "${joined//,/, }"
}

contains() {
  local needle="$1" item
  shift
  for item in "$@"; do
    [[ "$item" == "$needle" ]] && return 0
  done
  return 1
}

# Prints the first line of a git message file that is not a comment, not
# empty, and before the scissors line.
header_from_file() {
  local line
  while IFS= read -r line || [[ -n "$line" ]]; do
    [[ "$line" == "# ------------------------ >8 ------------------------" ]] && break
    [[ "$line" == \#* ]] && continue
    [[ -z "${line//[[:space:]]/}" ]] && continue
    printf '%s' "$line"
    return 0
  done
}

strict=false
length_limit=true
title=""
have_title=false
file=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --strict) strict=true ;;
    --no-length-limit) length_limit=false ;;
    --title)
      [[ $# -ge 2 ]] || usage_error "--title needs a value"
      title="$2"
      have_title=true
      shift
      ;;
    --list)
      printf 'type %s\n' "${TYPES[@]}"
      exit 0
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    -*) usage_error "unknown option: $1" ;;
    *)
      [[ -z "$file" ]] || usage_error "only one message file can be checked"
      file="$1"
      ;;
  esac
  shift
done

if [[ "$have_title" == true && -n "$file" ]]; then
  usage_error "pass either --title or a message file, not both"
elif [[ "$have_title" == true ]]; then
  HEADER="$title"
elif [[ -n "$file" ]]; then
  [[ -f "$file" ]] || usage_error "message file not found: $file"
  HEADER="$(header_from_file < "$file")"
else
  usage_error "nothing to check"
fi

[[ -n "${HEADER//[[:space:]]/}" ]] || invalid "the message is empty"

if [[ "$HEADER" =~ ^(fixup|squash|amend)!\  ]]; then
  if [[ "$strict" == true ]]; then
    invalid "autosquash commit; squash it with 'git rebase -i --autosquash' before merging"
  fi
  exit 0
fi

if [[ "$length_limit" == true && "${#HEADER}" -gt "$MAX_HEADER_LENGTH" ]]; then
  invalid "the header is ${#HEADER} characters; the limit is $MAX_HEADER_LENGTH"
fi

if [[ "$HEADER" =~ [[:space:]]$ ]]; then
  invalid "the header has trailing whitespace"
fi

# type, optional (scope), optional !, colon, exactly one space, summary.
if [[ ! "$HEADER" =~ ^([[:alpha:]]+)(\(([^\)]*)\))?(!)?:\ (.+)$ ]]; then
  invalid "not a Conventional Commits header"
fi

type="${BASH_REMATCH[1]}"
has_scope="${BASH_REMATCH[2]}"
scope="${BASH_REMATCH[3]}"
summary="${BASH_REMATCH[5]}"

if ! contains "$type" "${TYPES[@]}"; then
  invalid "unknown type '$type'; use one of: $(join "${TYPES[@]}")"
fi

if [[ -n "$has_scope" ]]; then
  [[ -n "$scope" ]] || invalid "empty scope '()'; drop the parentheses or name a scope"
  if [[ ! "$scope" =~ $SCOPE_PATTERN ]]; then
    invalid "invalid scope '$scope'; use one lower-case scope (letters, digits, hyphens), e.g. feat(journal): ..."
  fi
fi

if [[ ! "$summary" =~ ^[[:lower:][:digit:]] ]]; then
  invalid "the summary must start with a lower-case letter or a digit"
fi

if [[ "$summary" == *. ]]; then
  invalid "the summary must not end with a period"
fi

exit 0
