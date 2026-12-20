#!/usr/bin/env bash
# Re-vendors the agent skills, agents, and plugins listed in .agents/vendor.lock.json.
#
# Ported unchanged from escendit/orleans-streaming-nats (scripts/sync-agent-skills.sh
# @ 79a853a), which ported it from escendit/platform @ 85096da. The generated notices
# name this repository's rules (AGENTS.md, and the guides in docs/agents/ it links to).
# It follows the shell conventions in docs/agents/build.md -> Shell scripts.
#
# A lock entry is one of three kinds:
#   - "skill" (the default): one skill directory, vendored to .agents/skills/<name>/.
#   - "agent": one upstream agent file (<name>.agent.md), vendored with its notice to
#     .agents/agents/<name>/. It gets no generated copy: hosts use the repository's own
#     adapted agents in .claude/agents/, and the vendored file is their pinned source.
#   - "plugin": a whole plugin directory, vendored to .agents/plugins/<name>/. The
#     script also writes unchanged copies of the plugin's agents and skills where
#     agents look for them, and lists those copies in the plugin's UPSTREAM.md:
#       agents/<agent>.agent.md -> .claude/agents/<agent>.md
#       skills/<skill>/         -> .agents/skills/<skill>/ (plus a generated UPSTREAM.md)
#
# An entry pins a commit SHA either to a tag ("tag": the tag must point at the SHA)
# or to a branch ("ref": the SHA must be reachable from the branch).
#
# For every lock entry the script
#   1. validates every field before any network access,
#   2. checks the locked commit SHA against the entry's tag or branch,
#   3. downloads the source archive for that SHA from codeload.github.com,
#   4. extracts only the entry's path (plus the upstream LICENSE),
#   5. writes the files and a generated UPSTREAM.md, and a plugin's generated copies.
#
# Downloaded content is only copied, never executed.
#
# Requires: bash, curl, tar, jq, git, diff, cmp.
set -euo pipefail
export LC_ALL=C

usage() {
  cat << 'EOF'
Usage: scripts/sync-agent-skills.sh [--check]

Re-vendors every skill, agent, and plugin in .agents/vendor.lock.json into
.agents/skills/<name>/, .agents/agents/<name>/, or .agents/plugins/<name>/, and
writes a plugin's generated copies to .claude/agents/ and .agents/skills/.

Options:
  --check     Sync into a temporary directory and compare it with the committed
              files. Exits 1 if they differ. Changes nothing.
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

for tool in curl tar jq git diff cmp; do
  command -v "$tool" > /dev/null || die 2 "required tool not found: $tool"
done

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
LOCK="$ROOT/.agents/vendor.lock.json"
SKILLS="$ROOT/.agents/skills"
PLUGINS="$ROOT/.agents/plugins"
AGENTS="$ROOT/.claude/agents"
LOCK_REL=".agents/vendor.lock.json"

# The kinds of lock entry.
readonly KIND_SKILL="skill" KIND_PLUGIN="plugin" KIND_AGENT="agent"

[[ -f "$LOCK" ]] || die 2 "lock file not found: $LOCK_REL"
jq -e '.skills | type == "array" and all(type == "object")' "$LOCK" > /dev/null 2>&1 \
  || die 2 "$LOCK_REL must be JSON with a \"skills\" array of objects"

WORK="$(mktemp -d)"
STAGE=""
cleanup() {
  rm -rf "$WORK"
  if [[ -n "$STAGE" ]]; then rm -rf "$STAGE"; fi
}
trap cleanup EXIT

# Reads field $2 of lock entry $1, or "" when it is missing or not a string.
field() {
  local index="$1" name="$2"
  jq -r --argjson i "$index" --arg f "$name" '.skills[$i][$f] | if type == "string" then . else "" end' "$LOCK"
}

# Succeeds when lock entry $1 has field $2, whatever its value.
has_field() {
  local index="$1" name="$2"
  jq -e --argjson i "$index" --arg f "$name" '.skills[$i] | has($f)' "$LOCK" > /dev/null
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
  local ref="$1"
  [[ "$ref" =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ && "$ref" != *..* ]]
}

# Succeeds when $1 is a valid skill, plugin, or agent name.
is_valid_name() {
  local name="$1"
  [[ "$name" =~ ^[a-z0-9][a-z0-9-]*$ ]]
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

count="$(jq '.skills | length' "$LOCK")"
names=()
kinds=()
repositories=()
pin_types=()
pins=()
shas=()
paths=()
licenses=()

# Pass 1: validate everything before touching the network or the working tree.
for ((i = 0; i < count; i++)); do
  name="$(field "$i" name)"
  kind="$KIND_SKILL"
  if has_field "$i" kind; then kind="$(field "$i" kind)"; fi
  repository="$(field "$i" repository)"
  sha="$(field "$i" sha)"
  path="$(field "$i" path)"
  license="$(field "$i" license)"
  where="$LOCK_REL entry $i"

  is_valid_name "$name" || die 2 "$where: invalid name '$name'"
  [[ "$kind" == "$KIND_SKILL" || "$kind" == "$KIND_PLUGIN" || "$kind" == "$KIND_AGENT" ]] \
    || die 2 "$where: invalid kind '$kind' (expected skill, plugin, or agent)"
  if ! [[ "$repository" =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] \
    || ! is_safe_relative_path "$repository"; then
    die 2 "$where: invalid repository '$repository' (expected owner/repo)"
  fi
  if has_field "$i" tag && ! has_field "$i" ref; then
    pin_type="tag"
  elif has_field "$i" ref && ! has_field "$i" tag; then
    pin_type="ref"
  else
    die 2 "$where: needs exactly one of \"tag\" and \"ref\""
  fi
  pin="$(field "$i" "$pin_type")"
  is_safe_ref "$pin" || die 2 "$where: invalid $pin_type '$pin'"
  [[ "$sha" =~ ^[0-9a-f]{40}$ ]] \
    || die 2 "$where: invalid sha '$sha' (expected 40 lowercase hex characters)"
  is_safe_relative_path "$path" || die 2 "$where: invalid path '$path'"
  if [[ "$kind" == "$KIND_AGENT" && "$path" != *.agent.md ]]; then
    die 2 "$where: agent path '$path' must end in .agent.md"
  fi
  [[ "$license" == "MIT" ]] || die 2 "$where: unsupported license '$license' (only MIT is allowed)"
  if contains "$name" "${names[@]+"${names[@]}"}"; then
    die 2 "$where: duplicate name '$name'"
  fi

  names+=("$name")
  kinds+=("$kind")
  repositories+=("$repository")
  pin_types+=("$pin_type")
  pins+=("$pin")
  shas+=("$sha")
  paths+=("$path")
  licenses+=("$license")
done

# Fails unless tag $2 of repository $1 resolves to commit $3.
verify_tag() {
  local repository="$1" tag="$2" sha="$3" refs direct peeled actual
  refs="$(GIT_TERMINAL_PROMPT=0 git ls-remote --tags "https://github.com/$repository.git" \
    "refs/tags/$tag" "refs/tags/$tag^{}")" \
    || die 1 "could not list tags of $repository"
  direct="$(awk -v ref="refs/tags/$tag" '$2 == ref { print $1 }' <<< "$refs")"
  peeled="$(awk -v ref="refs/tags/$tag^{}" '$2 == ref { print $1 }' <<< "$refs")"
  actual="${peeled:-$direct}"
  [[ -n "$actual" ]] || die 1 "tag $tag not found in $repository"
  [[ "$actual" == "$sha" ]] \
    || die 1 "tag $tag of $repository does not point at $sha (it points at $actual); update $LOCK_REL"
}

# Fails unless commit $3 is in the history of branch $2 of repository $1. Fetches
# only commits (no trees or blobs) into the scratch repository $4. A commit from a
# fork is refused even though codeload would serve it under the parent repository.
verify_ref() {
  local repository="$1" ref="$2" sha="$3" git_dir="$4"
  git init -q --bare "$git_dir"
  git -C "$git_dir" remote add origin "https://github.com/$repository.git"
  GIT_TERMINAL_PROMPT=0 git -C "$git_dir" fetch -q --filter=tree:0 --no-tags origin \
    "+refs/heads/$ref:refs/remotes/origin/$ref" \
    || die 1 "could not fetch branch $ref of $repository"
  git -C "$git_dir" rev-list "refs/remotes/origin/$ref" > "$git_dir/history"
  grep -qxF "$sha" "$git_dir/history" \
    || die 1 "commit $sha is not reachable from branch $ref of $repository; update $LOCK_REL"
}

# Generated copies of the plugin being staged, filled in by stage_entry.
copy_agents=()
copy_skills=()

# Writes the generated UPSTREAM.md for lock entry $2 to $1, using license file $3.
write_upstream_notice() {
  local out="$1" i="$2" license_file="$3"
  local name="${names[$i]}" kind="${kinds[$i]}" repository="${repositories[$i]}"
  local pin="${pins[$i]}" sha="${shas[$i]}" path="${paths[$i]}" license="${licenses[$i]}"
  local dir pin_label agent skill
  dir=".agents/skills/$name"
  pin_label="Tag"
  if [[ "$kind" == "$KIND_PLUGIN" ]]; then dir=".agents/plugins/$name"; fi
  if [[ "$kind" == "$KIND_AGENT" ]]; then dir=".agents/agents/$name"; fi
  if [[ "${pin_types[$i]}" == "ref" ]]; then pin_label="Branch"; fi
  {
    echo "# Vendored $kind: $name"
    echo
    if [[ "$kind" == "$KIND_PLUGIN" ]]; then
      echo "Do not edit the files in this directory or the generated copies listed below. They are"
      echo "unchanged copies of an upstream plugin, and \`scripts/sync-agent-skills.sh --check\` fails"
      echo "in CI when they drift. To update, change \`$LOCK_REL\` and run"
      echo "\`scripts/sync-agent-skills.sh\`. This file is generated."
    elif [[ "$kind" == "$KIND_AGENT" ]]; then
      echo "Do not edit the files in this directory. \`$name.agent.md\` is an unchanged copy of an"
      echo "upstream agent, and \`scripts/sync-agent-skills.sh --check\` fails in CI when it drifts. To"
      echo "update, change \`$LOCK_REL\` and run \`scripts/sync-agent-skills.sh\`. This file is"
      echo "generated."
      echo
      echo "No host loads this file directly. It is the pinned source of an agent that this"
      echo "repository adapts in \`.claude/agents/\`, so review its diff whenever the pin changes."
    else
      echo "Do not edit the files in this directory. They are an unchanged copy of an upstream skill,"
      echo "and \`scripts/sync-agent-skills.sh --check\` fails in CI when they drift. To update, change"
      echo "\`$LOCK_REL\` and run \`scripts/sync-agent-skills.sh\`. This file is generated."
    fi
    echo
    echo "Repository rules in \`AGENTS.md\` take precedence over this $kind."
    echo
    echo "| Field | Value |"
    echo "|---|---|"
    echo "| Repository | https://github.com/$repository |"
    echo "| Path | \`$path\` |"
    echo "| $pin_label | \`$pin\` |"
    echo "| Commit | \`$sha\` |"
    echo "| Source | https://github.com/$repository/tree/$sha/$path |"
    echo "| License | $license |"
    if [[ "$kind" == "$KIND_PLUGIN" ]]; then
      echo
      echo "## Generated copies"
      echo
      echo "The sync script also copies the plugin's agents and skills, unchanged, to where agents"
      echo "look for them. Sources are relative to \`$dir\`."
      echo
      echo "| Copy | Source | Change |"
      echo "|---|---|---|"
      for agent in "${copy_agents[@]+"${copy_agents[@]}"}"; do
        echo "| \`.claude/agents/$agent.md\` | \`agents/$agent.agent.md\` | none |"
      done
      for skill in "${copy_skills[@]+"${copy_skills[@]}"}"; do
        echo "| \`.agents/skills/$skill/\` | \`skills/$skill/\` | adds \`UPSTREAM.md\` |"
      done
    fi
    echo
    echo "## Upstream license"
    echo
    echo '```text'
    cat "$license_file"
    echo '```'
  } > "$out"
}

# Writes the UPSTREAM.md of the generated copy of skill $2 from plugin $3 to $1.
write_copy_notice() {
  local out="$1" skill="$2" plugin="$3"
  {
    echo "# Generated skill: $skill"
    echo
    echo "Do not edit the files in this directory. They are an unchanged copy of \`skills/$skill/\`"
    echo "of the vendored plugin in \`.agents/plugins/$plugin/\`, and"
    echo "\`scripts/sync-agent-skills.sh --check\` fails in CI when they drift. The pinned source and"
    echo "its license are in \`.agents/plugins/$plugin/UPSTREAM.md\`. This file is generated."
    echo
    echo "Repository rules in \`AGENTS.md\` take precedence over this skill."
  } > "$out"
}

# Prints the generated copies of type $2 ("agents" or "skills") that the plugin
# notice $1 lists, one name per line. Prints nothing when $1 doesn't exist.
listed_copies() {
  local notice="$1" type="$2"
  [[ -f "$notice" ]] || return 0
  case "$type" in
    agents) sed -n "s/^| \`\.claude\/agents\/\([a-z0-9-]*\)\.md\` |.*/\1/p" "$notice" ;;
    skills) sed -n "s/^| \`\.agents\/skills\/\([a-z0-9-]*\)\/\` |.*/\1/p" "$notice" ;;
    *) die 2 "unknown copy type '$type'" ;;
  esac
}

# Every generated copy of this run, with the plugin that generates it.
all_copy_agents=()
all_copy_agent_owners=()
all_copy_skills=()
all_copy_skill_owners=()

# Records that plugin $3 generates the copy $2 of type $1 ("agent" or "skill").
claim_copy() {
  local type="$1" copy="$2" plugin="$3" j
  is_valid_name "$copy" || die 1 "plugin $plugin has an invalid $type name '$copy'"
  if [[ "$type" == "agent" ]]; then
    for ((j = 0; j < ${#all_copy_agents[@]}; j++)); do
      [[ "${all_copy_agents[$j]}" != "$copy" ]] \
        || die 1 "plugins ${all_copy_agent_owners[$j]} and $plugin both provide agent '$copy'"
    done
    all_copy_agents+=("$copy")
    all_copy_agent_owners+=("$plugin")
  else
    for ((j = 0; j < count; j++)); do
      [[ "${kinds[$j]}" != "$KIND_SKILL" || "${names[$j]}" != "$copy" ]] \
        || die 1 "plugin $plugin provides skill '$copy', which $LOCK_REL also vendors"
    done
    for ((j = 0; j < ${#all_copy_skills[@]}; j++)); do
      [[ "${all_copy_skills[$j]}" != "$copy" ]] \
        || die 1 "plugins ${all_copy_skill_owners[$j]} and $plugin both provide skill '$copy'"
    done
    all_copy_skills+=("$copy")
    all_copy_skill_owners+=("$plugin")
  fi
}

# Prints the "name" field of the YAML front matter of agent file $1, without quotes.
frontmatter_name() {
  local file="$1"
  awk '
    NR == 1 { if ($0 != "---") exit; next }
    $0 == "---" { exit }
    /^name:/ {
      sub(/^name:[ \t]*/, "")
      sub(/[ \t]+$/, "")
      gsub(/^["\047]|["\047]$/, "")
      print
      exit
    }
  ' "$file"
}

# Downloads and stages lock entry $1 (an index into the arrays) into directory $2.
# A plugin's generated copies go to $3/agents/<agent>.md and $3/skills/<skill>/.
stage_entry() {
  local i="$1" dest="$2" copies="$3"
  local name="${names[$i]}" kind="${kinds[$i]}" repository="${repositories[$i]}"
  local pin="${pins[$i]}" sha="${shas[$i]}" path="${paths[$i]}" license="${licenses[$i]}"
  local tmp="$WORK/$name" top expected_top src odd first_line file agent dir skill upstream_name

  mkdir -p "$tmp/x"
  if [[ "${pin_types[$i]}" == "tag" ]]; then
    verify_tag "$repository" "$pin" "$sha"
  else
    verify_ref "$repository" "$pin" "$sha" "$tmp/git"
  fi

  curl --proto '=https' --tlsv1.2 -fsSL --retry 3 \
    -o "$tmp/source.tar.gz" "https://codeload.github.com/$repository/tar.gz/$sha" \
    || die 1 "download of $repository@$sha failed"

  top="$(tar -tzf "$tmp/source.tar.gz" | sed -n '1p')"
  top="${top%%/*}"
  expected_top="${repository##*/}-$sha"
  [[ "$top" == "$expected_top" ]] \
    || die 1 "unexpected archive layout for $repository@$sha (top directory '$top')"

  tar -xzf "$tmp/source.tar.gz" -C "$tmp/x" --no-same-owner --no-same-permissions \
    "$top/$path" "$top/LICENSE" \
    || die 1 "$path or LICENSE not found in $repository@$sha"

  src="$tmp/x/$top/$path"
  if [[ "$kind" == "$KIND_SKILL" ]]; then
    [[ -f "$src/SKILL.md" ]] || die 1 "$repository@$sha:$path has no SKILL.md"
  elif [[ "$kind" == "$KIND_AGENT" ]]; then
    [[ -f "$src" && ! -L "$src" ]] || die 1 "$repository@$sha:$path is not a regular file"
    upstream_name="$(frontmatter_name "$src")"
    [[ "$upstream_name" == "$name" ]] \
      || die 1 "$repository@$sha:$path is named '$upstream_name' upstream, not '$name'; review before vendoring"
  else
    [[ -f "$src/plugin.json" && ! -L "$src/plugin.json" ]] \
      || die 1 "$repository@$sha:$path has no plugin.json"
  fi
  odd="$(find "$src" \( ! -type f ! -type d \) -o \( -type f -links +1 \))"
  [[ -z "$odd" ]] || die 1 "$repository@$sha:$path contains links or special files: $odd"
  [[ -f "$tmp/x/$top/LICENSE" && ! -L "$tmp/x/$top/LICENSE" ]] \
    || die 1 "$repository@$sha has no regular LICENSE file"
  first_line="$(sed -n '1p' "$tmp/x/$top/LICENSE")"
  [[ "$first_line" == "$license License" || "$first_line" == "The $license License ($license)" ]] \
    || die 1 "upstream LICENSE of $repository@$sha is no longer $license; review before vendoring"

  mkdir -p "$dest"
  if [[ "$kind" == "$KIND_AGENT" ]]; then
    cp "$src" "$dest/$name.agent.md"
  else
    cp -R "$src/." "$dest/"
  fi
  chmod -R u=rwX,go=rX "$dest"

  copy_agents=()
  copy_skills=()
  if [[ "$kind" == "$KIND_PLUGIN" ]]; then
    for file in "$dest"/agents/*.agent.md; do
      [[ -f "$file" ]] || continue
      agent="${file##*/}"
      agent="${agent%.agent.md}"
      claim_copy agent "$agent" "$name"
      mkdir -p "$copies/agents"
      cp "$file" "$copies/agents/$agent.md"
      copy_agents+=("$agent")
    done
    for dir in "$dest"/skills/*/; do
      [[ -d "$dir" ]] || continue
      dir="${dir%/}"
      skill="${dir##*/}"
      claim_copy skill "$skill" "$name"
      [[ -f "$dir/SKILL.md" ]] || die 1 "skill $skill of plugin $name has no SKILL.md"
      [[ ! -e "$dir/UPSTREAM.md" ]] \
        || die 1 "skill $skill of plugin $name has its own UPSTREAM.md; review before vendoring"
      mkdir -p "$copies/skills/$skill"
      cp -R "$dir/." "$copies/skills/$skill/"
      write_copy_notice "$copies/skills/$skill/UPSTREAM.md" "$skill" "$name"
      copy_skills+=("$skill")
    done
  fi
  write_upstream_notice "$dest/UPSTREAM.md" "$i" "$tmp/x/$top/LICENSE"
}

# Prints the directory of lock entry $1, relative to the repository root.
entry_dir() {
  local i="$1"
  if [[ "${kinds[$i]}" == "$KIND_PLUGIN" ]]; then
    echo ".agents/plugins/${names[$i]}"
  elif [[ "${kinds[$i]}" == "$KIND_AGENT" ]]; then
    echo ".agents/agents/${names[$i]}"
  else
    echo ".agents/skills/${names[$i]}"
  fi
}

if [[ "$mode" == "check" ]]; then
  status=0
  for ((i = 0; i < ${#names[@]}; i++)); do
    stage_entry "$i" "$WORK/expected/$(entry_dir "$i")" "$WORK/copies"
  done

  # Every directory under .agents/skills/, .agents/agents/ and .agents/plugins/ needs an owner.
  for parent in skills agents plugins; do
    [[ -d "$ROOT/.agents/$parent" ]] || continue
    for entry in "$ROOT/.agents/$parent"/* "$ROOT/.agents/$parent"/.[!.]*; do
      [[ -e "$entry" || -L "$entry" ]] || continue
      base="${entry##*/}"
      listed=false
      for ((i = 0; i < ${#names[@]}; i++)); do
        [[ "$(entry_dir "$i")" != ".agents/$parent/$base" ]] || listed=true
      done
      if [[ "$parent" == "skills" ]] && contains "$base" "${all_copy_skills[@]+"${all_copy_skills[@]}"}"; then
        listed=true
      fi
      if [[ "$listed" == false ]]; then
        echo "error: .agents/$parent/$base is not listed in $LOCK_REL" >&2
        status=1
      fi
    done
  done

  for ((i = 0; i < ${#names[@]}; i++)); do
    dir="$(entry_dir "$i")"
    if ! diff -r "$WORK/expected/$dir" "$ROOT/$dir" > "$WORK/${names[$i]}.diff" 2>&1; then
      echo "error: $dir differs from upstream ${repositories[$i]}@${pins[$i]}" >&2
      sed -n '1,40p' "$WORK/${names[$i]}.diff" >&2
      status=1
    else
      echo "ok: $dir matches ${repositories[$i]}@${pins[$i]} (${shas[$i]})"
    fi
  done

  for ((j = 0; j < ${#all_copy_agents[@]}; j++)); do
    agent="${all_copy_agents[$j]}"
    copy=".claude/agents/$agent.md"
    origin=".agents/plugins/${all_copy_agent_owners[$j]}/agents/$agent.agent.md"
    if [[ ! -f "$ROOT/$copy" ]]; then
      echo "error: $copy is missing; it is generated from $origin" >&2
      status=1
    elif ! cmp -s "$WORK/copies/agents/$agent.md" "$ROOT/$copy"; then
      echo "error: $copy differs from $origin" >&2
      diff "$WORK/copies/agents/$agent.md" "$ROOT/$copy" | sed -n '1,40p' >&2 || true
      status=1
    fi
  done
  for ((j = 0; j < ${#all_copy_skills[@]}; j++)); do
    skill="${all_copy_skills[$j]}"
    copy=".agents/skills/$skill"
    origin=".agents/plugins/${all_copy_skill_owners[$j]}/skills/$skill"
    if ! diff -r "$WORK/copies/skills/$skill" "$ROOT/$copy" > "$WORK/copy-$skill.diff" 2>&1; then
      echo "error: $copy differs from $origin" >&2
      sed -n '1,40p' "$WORK/copy-$skill.diff" >&2
      status=1
    fi
  done
  if [[ "$status" -ne 0 ]]; then
    echo "Run scripts/sync-agent-skills.sh and commit the result." >&2
  fi
  exit "$status"
fi

# Sync: stage every entry first, so a failure leaves the working tree untouched.
mkdir -p "$ROOT/.agents"
STAGE="$(mktemp -d "$ROOT/.agents/.sync.XXXXXX")"
for ((i = 0; i < ${#names[@]}; i++)); do
  stage_entry "$i" "$STAGE/${names[$i]}" "$STAGE/.copies"
done

# Copies that the committed plugin notices list. Only these may be replaced or removed.
previous_agents=()
previous_skills=()
if [[ -d "$PLUGINS" ]]; then
  for notice in "$PLUGINS"/*/UPSTREAM.md; do
    [[ -f "$notice" ]] || continue
    while IFS= read -r copy; do previous_agents+=("$copy"); done < <(listed_copies "$notice" agents)
    while IFS= read -r copy; do previous_skills+=("$copy"); done < <(listed_copies "$notice" skills)
  done
fi

# Never overwrite an agent or skill that no plugin generated, such as a hand-written agent.
for agent in "${all_copy_agents[@]+"${all_copy_agents[@]}"}"; do
  if [[ -e "$AGENTS/$agent.md" || -L "$AGENTS/$agent.md" ]] \
    && ! contains "$agent" "${previous_agents[@]+"${previous_agents[@]}"}"; then
    die 1 "refusing to overwrite .claude/agents/$agent.md: no vendored plugin generated it; rename or remove it first"
  fi
done
for skill in "${all_copy_skills[@]+"${all_copy_skills[@]}"}"; do
  if [[ -e "$SKILLS/$skill" || -L "$SKILLS/$skill" ]] \
    && ! contains "$skill" "${previous_skills[@]+"${previous_skills[@]}"}"; then
    die 1 "refusing to overwrite .agents/skills/$skill: no vendored plugin generated it; rename or remove it first"
  fi
done

for ((i = 0; i < ${#names[@]}; i++)); do
  name="${names[$i]}"
  dir="$(entry_dir "$i")"
  if [[ "${kinds[$i]}" == "$KIND_PLUGIN" ]]; then
    # Remove the copies this plugin generated before and doesn't generate any more.
    while IFS= read -r copy; do
      if ! contains "$copy" "${all_copy_agents[@]+"${all_copy_agents[@]}"}"; then
        rm -f "${AGENTS:?}/$copy.md"
        echo "removed: .claude/agents/$copy.md (no longer in $name)"
      fi
    done < <(listed_copies "$ROOT/$dir/UPSTREAM.md" agents)
    while IFS= read -r copy; do
      if ! contains "$copy" "${all_copy_skills[@]+"${all_copy_skills[@]}"}"; then
        rm -rf "${SKILLS:?}/$copy"
        echo "removed: .agents/skills/$copy (no longer in $name)"
      fi
    done < <(listed_copies "$ROOT/$dir/UPSTREAM.md" skills)
  fi
  mkdir -p "$(dirname "$ROOT/$dir")"
  rm -rf "${ROOT:?}/$dir"
  mv "$STAGE/$name" "$ROOT/$dir"
  echo "synced: $dir <- ${repositories[$i]}@${pins[$i]} (${shas[$i]})"
done
for agent in "${all_copy_agents[@]+"${all_copy_agents[@]}"}"; do
  mkdir -p "$AGENTS"
  rm -f "${AGENTS:?}/$agent.md"
  mv "$STAGE/.copies/agents/$agent.md" "$AGENTS/$agent.md"
  echo "generated: .claude/agents/$agent.md"
done
for skill in "${all_copy_skills[@]+"${all_copy_skills[@]}"}"; do
  mkdir -p "$SKILLS"
  rm -rf "${SKILLS:?}/$skill"
  mv "$STAGE/.copies/skills/$skill" "$SKILLS/$skill"
  echo "generated: .agents/skills/$skill"
done
