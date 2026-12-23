#!/usr/bin/env bash
# Scan a local image with Trivy: a HIGH or CRITICAL vulnerability that has a fix fails, unless .trivyignore.yaml
# excepts it and the date has not passed. The scanner reads a saved copy of the image (no Docker socket).
#
# Usage (in CI, from the repository root): tools/scan-image.sh <image>
# Needs RUNNER_TEMP. The scanner's version is in .github/pins/Dockerfile.
set -euo pipefail

[ "$#" -eq 1 ] || { echo "usage: $0 <image>" >&2; exit 2; }
: "${RUNNER_TEMP:?}"
scanner=$("$(dirname "$0")/pin.sh" trivy)

docker save "$1" -o "$RUNNER_TEMP/image.tar"
mkdir -p "$RUNNER_TEMP/trivy"
docker run --rm -u "$(id -u):$(id -g)" \
  -v "$RUNNER_TEMP/image.tar:/image.tar:ro" -v "$RUNNER_TEMP/trivy:/cache" \
  -v "$PWD/.trivyignore.yaml:/trivyignore.yaml:ro" \
  "$scanner" image --cache-dir /cache --input /image.tar \
  --scanners vuln --severity HIGH,CRITICAL --ignore-unfixed --no-progress \
  --ignorefile /trivyignore.yaml --exit-code 1
