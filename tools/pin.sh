#!/usr/bin/env bash
# Print a pinned tool version, so that each is written once.
#   tools/pin.sh trivy|postgres   the image (tag and digest), from .github/pins/Dockerfile
#   tools/pin.sh node             the version number, from the root Dockerfile
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
case "${1:-}" in
  node) value=$(sed -n 's/^FROM node:\([0-9][0-9.]*\)-.* AS assets$/\1/p' "$root/Dockerfile") ;;
  trivy | postgres) value=$(sed -n "s/^FROM \([^ ]*\) AS $1\$/\1/p" "$root/.github/pins/Dockerfile") ;;
  *) echo "usage: $0 trivy|postgres|node" >&2; exit 2 ;;
esac
# Exactly one line, or the caller would run with nothing or with two.
[ -n "$value" ] && [ "$(wc -l <<<"$value")" -eq 1 ] || { echo "$0: want exactly one pin for $1" >&2; exit 1; }
printf '%s\n' "$value"
