#!/usr/bin/env bash
# Checks the repository overlays in .agents/skill-overlays/<plugin>/<skill>.md against
# the vendored plugins in .agents/plugins/.
#
# Ported unchanged from escendit/orleans-streaming-nats (scripts/check-skill-overlays.sh
# @ 79a853a), which ported it from escendit/platform @ 85096da. It follows the shell
# conventions in docs/agents/build.md -> Shell scripts.
#
# A vendored skill applies an overlay only when the overlay's frontmatter declares
#   core: <plugin>/<skill>
#   binding-revision: "<the revision in the skill's own metadata>"
#   mode: extend
# and ignores it otherwise (see .agents/plugins/<plugin>/OVERLAYS.md). This check
# makes that failure visible in CI, for example when a Renovate update bumps a
# skill's binding-revision, instead of the overlay being dropped silently.
#
# Requires: bash, awk, sed, find.
set -euo pipefail
export LC_ALL=C

usage() {
  cat <<'EOF'
Usage: scripts/check-skill-overlays.sh

Checks that every overlay in .agents/skill-overlays/<plugin>/<skill>.md binds an
overlay-capable skill of a vendored plugin, with a matching core,
binding-revision, and mode.

Options:
  -h, --help  Show this help.

Exit status: 0 valid, 1 invalid overlay, 2 usage error.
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
OVERLAYS_REL=".agents/skill-overlays"
OVERLAYS="$ROOT/$OVERLAYS_REL"
PLUGINS="$ROOT/.agents/plugins"

# Prints the YAML frontmatter of file $1: the lines between the opening and the
# closing "---". Prints nothing when the file doesn't start with "---".
frontmatter() {
  local file="$1"
  awk 'NR == 1 && $0 != "---" { exit } NR == 1 { next } $0 == "---" { exit } { print }' "$file"
}

# Prints the scalar value of key $2 in the frontmatter of file $1, without quotes.
# $3 is the key's indentation ("" for a top-level key). Prints "" when it's missing.
frontmatter_value() {
  local file="$1" key="$2" indent="${3-}"
  frontmatter "$file" \
    | sed -n "s/^$indent$key:[[:space:]]*//p" \
    | sed -n '1{s/[[:space:]]*$//;s/^"\(.*\)"$/\1/;s/^'"'"'\(.*\)'"'"'$/\1/;p;}'
}

status=0
problem() {
  echo "error: $1" >&2
  status=1
}

if [[ -d "$OVERLAYS" ]]; then
  # A skill only reads .agents/skill-overlays/<plugin>/<skill>.md, so anything else,
  # such as a misplaced or misnamed overlay, would be ignored without a word.
  while IFS= read -r -d '' entry; do
    rel="${entry#"$ROOT/"}"
    inner="${entry#"$OVERLAYS/"}"
    if [[ ! -f "$entry" || -L "$entry" || ! "$inner" =~ ^[^/]+/[^/]+\.md$ ]]; then
      problem "$rel: not an overlay path (expected $OVERLAYS_REL/<plugin>/<skill>.md)"
    fi
  done < <(find "$OVERLAYS" -mindepth 1 \( ! -type d -o -type d -path "$OVERLAYS/*/*.md" \) -print0)

  for overlay in "$OVERLAYS"/*/*.md; do
    [[ -f "$overlay" ]] || continue
    rel="${overlay#"$ROOT/"}"
    skill="${overlay##*/}"
    skill="${skill%.md}"
    plugin="${overlay%/*}"
    plugin="${plugin##*/}"
    skill_file="$PLUGINS/$plugin/skills/$skill/SKILL.md"

    if [[ ! -f "$PLUGINS/$plugin/plugin.json" ]]; then
      problem "$rel: no vendored plugin $plugin in .agents/plugins/"
      continue
    fi
    if [[ ! -f "$skill_file" ]]; then
      problem "$rel: $plugin has no skill $skill"
      continue
    fi
    if [[ "$(frontmatter_value "$skill_file" binding '  ')" != "optional-overlay" ]]; then
      problem "$rel: skill $plugin/$skill doesn't support overlays (no metadata binding: optional-overlay)"
      continue
    fi

    core="$(frontmatter_value "$overlay" core)"
    revision="$(frontmatter_value "$overlay" binding-revision)"
    mode="$(frontmatter_value "$overlay" mode)"
    expected_revision="$(frontmatter_value "$skill_file" binding-revision '  ')"
    valid=true
    if [[ "$core" != "$plugin/$skill" ]]; then
      problem "$rel: core is '$core', expected '$plugin/$skill'"
      valid=false
    fi
    if [[ -z "$expected_revision" || "$revision" != "$expected_revision" ]]; then
      problem "$rel: binding-revision mismatch: overlay has '$revision', skill $plugin/$skill has '$expected_revision'; re-review the overlay against the skill"
      valid=false
    fi
    if [[ "$mode" != "extend" ]]; then
      problem "$rel: mode is '$mode', expected 'extend'"
      valid=false
    fi
    if [[ "$valid" == true ]]; then
      echo "ok: $rel binds $plugin/$skill (binding-revision $revision)"
    fi
  done
fi

exit "$status"
