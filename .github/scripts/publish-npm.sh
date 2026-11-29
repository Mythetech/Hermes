#!/usr/bin/env bash
# Builds the npm packages and publishes them at one version, skipping any already on npm.
# Usage: publish-npm.sh <version> [--dry-run]. To publish from a machine, run `npm login` first.
set -euo pipefail

version="${1:-}"
mode="${2:-}"

if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || [[ -n "$mode" && "$mode" != "--dry-run" ]]; then
  echo "Usage: $0 <version> [--dry-run], with a version such as 1.5.0 or 1.5.0-preview.42" >&2
  exit 2
fi

root="$(cd "$(dirname "$0")/../.." && pwd)"
stage="$(mktemp -d)"
trap 'rm -rf "$stage"' EXIT

# A prerelease goes to the preview tag, so `npm install` keeps resolving the last release.
tag=latest
[[ "$version" == *-* ]] && tag=preview

publish_args=(--access public --tag "$tag")
[[ "$mode" == "--dry-run" ]] && publish_args+=(--dry-run)

echo "::group::Build"
(cd "$root/packages/hermes-bridge" && npm ci && npm run clean && npm run build && npm test)
(cd "$root/packages/hermes-react" && npm ci && npm run clean && npm run build)
(cd "$root/packages/hermes-svelte" && npm ci)
echo "::endgroup::"

publish() {
  local dir="$1"
  local name
  name="$(cd "$root/packages/$dir" && node -p "require('./package.json').name")"

  if [[ "$(npm view "$name@$version" version 2>/dev/null || true)" == "$version" ]]; then
    echo "$name@$version is already on npm, skipping"
    return
  fi

  # Publish from an unpacked copy, so the version stamp never touches the working tree.
  mkdir -p "$stage/$dir.tgz.d" "$stage/$dir"
  (cd "$root/packages/$dir" && npm pack --pack-destination "$stage/$dir.tgz.d" --loglevel warn >/dev/null)
  tar -xzf "$stage/$dir.tgz.d"/*.tgz -C "$stage/$dir" --strip-components=1
  cp "$root/LICENSE" "$stage/$dir/LICENSE"

  (
    cd "$stage/$dir"
    npm version "$version" --no-git-tag-version --allow-same-version >/dev/null
    if [[ "$dir" != "hermes-bridge" ]]; then
      npm pkg set "peerDependencies.@mythetech/hermes-bridge=^$version"
      npm pkg delete "devDependencies.@mythetech/hermes-bridge"
    fi
    npm publish "${publish_args[@]}"
  )
}

# The bridge goes first: the other two name it as a peer dependency.
publish hermes-bridge
publish hermes-react
publish hermes-svelte
