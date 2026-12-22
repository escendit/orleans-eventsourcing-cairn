#!/usr/bin/env bash
# Checks for the release workflows (.github/workflows/release.yml and
# .github/workflows/release-drafter.yml).
#
# The package version is $(OrleansVersion)[.$(PackageRevision)] from the committed
# files, plus a prerelease suffix rc.N that comes from the release tag (see
# "Releasing" in docs/agents/build.md). The checks never touch the network: the workflows
# fetch the nuget.org index and the GitHub releases, and pass them in.
#
# Usage:
#   release-check.sh tag <tag> <version> <prerelease>
#       Fails unless <tag> is v<version> (<prerelease> false) or v<version>-rc.N
#       (<prerelease> true, N >= 1). Prints the suffix: empty, or rc.N.
#   release-check.sh unpublished <version>   < index.json
#       Fails if <version> is in the nuget.org flat container index on stdin.
#       Empty stdin means the package isn't on nuget.org yet.
#   release-check.sh on-main <tag> <main-ref>
#       Fails unless the tag's commit is on <main-ref>. Runs in the repository.
#   release-check.sh draft-version <version> <released>
#       Prints the version of the stable draft: <version>, or its next revision
#       when <version> is already released (<released> true).
#   release-check.sh prerelease-version <base>   < published tags
#       Prints <base>-rc.N, where N is one more than the highest rc of <base>
#       among the published release tags on stdin (one per line).
#   release-check.sh baseline <last-tag>
#       Prints the baseline the release notes list changes since: <last-tag>, or,
#       before the first published release (<last-tag> empty), the root commit
#       of HEAD. Runs in the repository, which needs its full history.
#
# Errors are GitHub Actions ::error:: annotations on stderr.
set -euo pipefail

readonly TAG_PREFIX="v"
readonly RC_PREFIX="rc."
readonly TRUE="true"
readonly FALSE="false"
readonly STABLE_VERSION_PATTERN='^[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?$'
readonly RC_NUMBER_PATTERN='^[1-9][0-9]*$'
readonly USAGE="usage: release-check.sh tag|unpublished|on-main|draft-version|prerelease-version|baseline <arguments>"

error() {
  local message="$1"
  echo "::error::$message" >&2
  return 1
}

usage_error() {
  local message="$1"
  error "$message ($USAGE)"
}

expect_arguments() {
  local expected="$1"
  local actual="$2"
  local command="$3"
  [[ "$actual" -eq "$expected" ]] || usage_error "$command expects $expected argument(s), got $actual"
}

expect_boolean() {
  local name="$1"
  local value="$2"
  case "$value" in
    "$TRUE" | "$FALSE") ;;
    *) error "$name must be true or false, got '$value'" ;;
  esac
}

expect_stable_version() {
  local version="$1"
  [[ "$version" =~ $STABLE_VERSION_PATTERN ]] || error "'$version' is not a version such as 10.4.2 or 10.4.2.1"
}

# Prints the NuGet normalized form of a version: lower case, no leading zeros,
# and no fourth component when it's 0 (10.4.2.0-RC.1 becomes 10.4.2-rc.1).
normalize_version() {
  local version="${1,,}"
  local release="${version%%-*}"
  local suffix=""
  [[ "$release" == "$version" ]] || suffix="-${version#*-}"
  local parts=() normalized=() part
  IFS=. read -r -a parts <<< "$release"
  for part in "${parts[@]}"; do
    if [[ "$part" =~ ^[0-9]+$ ]]; then
      normalized+=("$((10#$part))")
    else
      normalized+=("$part")
    fi
  done
  if [[ "${#normalized[@]}" -eq 4 && "${normalized[3]}" == "0" ]]; then
    unset 'normalized[3]'
  fi
  local joined
  joined="$(IFS=.; echo "${normalized[*]}")"
  echo "$joined$suffix"
}

check_tag() {
  local tag="$1"
  local version="$2"
  local prerelease="$3"
  expect_boolean "prerelease" "$prerelease"
  local stable_tag="$TAG_PREFIX$version"
  if [[ "$tag" == "$stable_tag" ]]; then
    [[ "$prerelease" == "$FALSE" ]] \
      || error "release $tag is marked as a pre-release, but its tag has no -rc.N suffix"
    return 0
  fi
  if [[ "$tag" != "$stable_tag-"* ]]; then
    error "tag $tag doesn't match the package version: expected $stable_tag or $stable_tag-rc.N"
  fi
  local suffix="${tag#"$stable_tag"-}"
  local number="${suffix#"$RC_PREFIX"}"
  if [[ "$suffix" != "$RC_PREFIX"* || ! "$number" =~ $RC_NUMBER_PATTERN ]]; then
    error "tag $tag has the prerelease suffix '$suffix': only rc.N (N >= 1, no leading zeros) is released"
  fi
  [[ "$prerelease" == "$TRUE" ]] \
    || error "tag $tag has a prerelease suffix, but the release isn't marked as a pre-release"
  echo "$suffix"
}

check_unpublished() {
  local version="$1"
  local index
  index="$(cat)"
  if [[ -z "$index" ]]; then
    return 0
  fi
  local published
  published="$(jq -r '.versions[]' <<< "$index" 2>/dev/null)" \
    || error "the nuget.org index isn't a flat container index.json"
  local wanted candidate
  wanted="$(normalize_version "$version")"
  while IFS= read -r candidate; do
    [[ -n "$candidate" ]] || continue
    if [[ "$(normalize_version "$candidate")" == "$wanted" ]]; then
      error "version $version is already on nuget.org"
    fi
  done <<< "$published"
}

check_on_main() {
  local tag="$1"
  local main_ref="$2"
  local commit
  commit="$(git rev-parse --verify --quiet "refs/tags/$tag^{commit}")" \
    || error "tag $tag doesn't exist"
  git merge-base --is-ancestor "$commit" "$main_ref" \
    || error "tag $tag ($commit) isn't on $main_ref: release from main only"
}

draft_version() {
  local version="$1"
  local released="$2"
  expect_stable_version "$version"
  expect_boolean "released" "$released"
  if [[ "$released" == "$FALSE" ]]; then
    echo "$version"
    return 0
  fi
  local parts=()
  IFS=. read -r -a parts <<< "$version"
  if [[ "${#parts[@]}" -eq 4 ]]; then
    echo "${parts[0]}.${parts[1]}.${parts[2]}.$((10#${parts[3]} + 1))"
  else
    echo "$version.1"
  fi
}

prerelease_version() {
  local base="$1"
  expect_stable_version "$base"
  local prefix="$TAG_PREFIX$base-$RC_PREFIX"
  local highest=0 tag number
  # The last tag may have no trailing newline.
  while IFS= read -r tag || [[ -n "$tag" ]]; do
    [[ "$tag" == "$prefix"* ]] || continue
    number="${tag#"$prefix"}"
    [[ "$number" =~ $RC_NUMBER_PATTERN ]] || continue
    if (( number > highest )); then
      highest="$number"
    fi
  done
  echo "$base-$RC_PREFIX$((highest + 1))"
}

release_baseline() {
  local last_tag="$1"
  if [[ -n "$last_tag" ]]; then
    echo "$last_tag"
    return 0
  fi
  # In a shallow clone, the oldest fetched commit looks like a root.
  local shallow
  shallow="$(git rev-parse --is-shallow-repository)" \
    || error "can't tell whether the repository is shallow"
  [[ "$shallow" == "$FALSE" ]] \
    || error "the repository is a shallow clone: fetch the full history to find the root commit"
  local roots
  roots="$(git rev-list --max-parents=0 HEAD)" || error "can't list the root commits of HEAD"
  [[ -n "$roots" ]] || error "HEAD has no root commit"
  [[ "$roots" != *$'\n'* ]] \
    || error "HEAD has more than one root commit, so there's no single baseline before the first release"
  echo "$roots"
}

main() {
  if [[ "$#" -eq 0 ]]; then
    usage_error "missing command"
  fi
  local command="$1"
  shift
  case "$command" in
    tag)
      expect_arguments 3 "$#" "$command"
      check_tag "$@"
      ;;
    unpublished)
      expect_arguments 1 "$#" "$command"
      check_unpublished "$@"
      ;;
    on-main)
      expect_arguments 2 "$#" "$command"
      check_on_main "$@"
      ;;
    draft-version)
      expect_arguments 2 "$#" "$command"
      draft_version "$@"
      ;;
    prerelease-version)
      expect_arguments 1 "$#" "$command"
      prerelease_version "$@"
      ;;
    baseline)
      expect_arguments 1 "$#" "$command"
      release_baseline "$@"
      ;;
    *)
      usage_error "unknown command '$command'"
      ;;
  esac
}

main "$@"
