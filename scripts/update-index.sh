#!/bin/sh
# update-index.sh [--check] <component> <version>: records a component's release in components.json on the release tagged index, which
# dockyard and the one-liners read to find each component's latest release. What it requires of the other components comes
# from component-requires.json next to this script; raise a version there when the apps need something a new engine brings.
# A prerelease asks for that prerelease of the other, since 1.2.0-beta.1 is older than the 1.2.0 it leads to. --check only
# says whether what it requires is out, for before the release is published.
# A component's entry is its newest stable release by semver, so a fix released on an older line never replaces a newer
# one, and dockyard versions that know nothing of prereleases never see one. Its "prerelease", only while one is newer
# than that release, is its newest prerelease, for those who chose to include prereleases.
# Workflows run this under one concurrency group, so two releases never write the file at once. Needs gh and jq.
set -eu
check=false
[ "$1" = --check ] && { check=true; shift; }
component="$1"; version="$2"
here="$(cd "$(dirname "$0")" && pwd)"
requires="$(jq -c --arg c "$component" --arg v "$version" '.[$c] // null
  | if . == null then . else with_entries(. as $need | if ($v | startswith("\($need.value)-")) then .value = $v else . end) end' "$here/component-requires.json")"
repo="${GITHUB_REPOSITORY:-byhofman/dockyard}"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

if [ "$check" = false ] && ! gh release view index --repo "$repo" >/dev/null 2>&1; then
  gh release create index --repo "$repo" --title "Component index" --latest=false \
    --notes "components.json names each Dockyard component's latest release. See docs/decisions.md, "Components release on their own"."
fi
gh release download index --repo "$repo" --pattern components.json --dir "$work" 2>/dev/null || echo '{}' > "$work/components.json"

# A release nobody can install, since what it requires is not out, is not offered: release that first and run this again.
missing="$(jq -r -L "$here" --argjson r "$requires" 'include "semver"; . as $index | $r // {} | to_entries[]
  | . as $need | [$index[$need.key].version, $index[$need.key].prerelease.version] | map(select(. != null))
  | select(any(.[]; . == $need.value or newer(.; $need.value)) | not) | "\($need.key) \($need.value)"' "$work/components.json")"
if [ -n "$missing" ]; then
  echo "update-index: $component $version requires $missing, which is not released; release that first" >&2
  exit 1
fi
[ "$check" = true ] && exit 0

jq --arg c "$component" --arg v "$version" --arg t "$component/v$version" --argjson r "$requires" \
  -L "$here" -f "$here/update-index.jq" "$work/components.json" > "$work/next.json"
mv "$work/next.json" "$work/components.json"
gh release upload index "$work/components.json" --repo "$repo" --clobber
cat "$work/components.json"
