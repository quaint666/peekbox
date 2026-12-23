#!/usr/bin/env bash
# The upgrade test: a rollback puts the previous image back and leaves the new schema, so the previous image must work on
# it. For each previous version, on a fresh throwaway Postgres:
#
#   previous bundle, previous site writes
#   new bundle,      new site reads that, and writes
#   previous bundle again (a rollback runs it: it must exit 0), previous site reads, writes and deletes
#
# Usage (in CI): tools/upgrade-check.sh <new image> <new tag>
# Needs APP_IMAGE, CI_NAME, PROD_TAG and PROD_APP_DIGEST (repository variables, set after each release to production).
# LAST_MAIN=true also tests against the last image published from main, which is what staging rolls back to.
# When it fails: change the schema in two releases (add first, remove once production no longer uses the old one).
#
# The run log must hold ONE ghcr.io/quaint666/peekbox@sha256 line, the pushed one (the homelab reads it), so previous
# images are pulled quietly and run under a local name. Do not add `set -x`.
set -euo pipefail

[ "$#" -eq 2 ] || { echo "usage: $0 <new image> <new tag>" >&2; exit 2; }
NEW_IMAGE=$1
NEW_TAG=$2
: "${APP_IMAGE:?}" "${CI_NAME:?}"

[[ ${PROD_TAG:-} =~ ^[0-9a-f]{12}$ && ${PROD_APP_DIGEST:-} =~ ^sha256:[0-9a-f]{64}$ ]] || {
  echo "the repository variables PROD_TAG and PROD_APP_DIGEST are not set (or are not a tag and a digest)" >&2
  exit 1
}

NET="$CI_NAME-upgrade"
PG="$NET-pg"
WEB="$NET-web"
PREVIOUS="$CI_NAME-previous:local"
TOOLS=$(dirname "$0")
STATE=$(mktemp -d)
DB="Host=$PG;Username=peekbox;Password=ci;Database=peekbox"

cleanup() {
  docker rm -f "$WEB" "$PG" >/dev/null 2>&1 || true
  docker network rm "$NET" >/dev/null 2>&1 || true
}

finish() {
  local code=$?
  if [ "$code" -ne 0 ]; then docker logs "$WEB" 2>&1 | tail -40 || true; fi
  cleanup
  docker rmi "$PREVIOUS" >/dev/null 2>&1 || true
  rm -rf "$STATE"
}
trap finish EXIT

pull_quietly() { # reference -> $PREVIOUS; nothing of the reference reaches the log
  docker pull -q "$1" >/dev/null 2>&1 && docker tag "$1" "$PREVIOUS"
}

fresh_database() {
  cleanup
  docker network create "$NET" >/dev/null
  docker run -d --name "$PG" --network "$NET" --memory=512m --memory-swap=512m \
    -e POSTGRES_USER=peekbox -e POSTGRES_PASSWORD=ci -e POSTGRES_DB=peekbox postgres:19 >/dev/null
  for _ in $(seq 1 60); do
    if docker exec "$PG" pg_isready -q -h 127.0.0.1 -U peekbox -d peekbox; then return; fi
    sleep 1
  done
  echo "Postgres did not start" >&2
  return 1
}

migrate() { # image
  docker run --rm --network "$NET" --entrypoint /app/efbundle -e ConnectionStrings__Default="$DB" "$1" >"$STATE/migrate.log" 2>&1 || {
    echo "the migration bundle failed:" >&2
    tail -20 "$STATE/migrate.log" >&2
    return 1
  }
}

# Starts the image's site, runs the check against it, stops it: image, then "verify" and/or "write" with a state name.
with_site() {
  local image=$1
  shift
  docker run -d --name "$WEB" --network "$NET" --memory=256m --memory-swap=256m -p 127.0.0.1:18080:8080 \
    -e ConnectionStrings__Default="$DB" -e ForwardedHeaders__Hops=1 -e AllowedHosts=localhost "$image" >/dev/null
  local up=
  for _ in $(seq 1 30); do
    if [ "$(curl -s http://localhost:18080/healthz || true)" = ok ]; then up=1; break; fi
    sleep 1
  done
  [ -n "$up" ] || { echo "the site did not answer /healthz" >&2; return 1; }
  while [ "$#" -gt 0 ]; do
    node "$TOOLS/order-check.mjs" "$1" http://localhost:18080 "$STATE/$2.json"
    shift 2
  done
  docker rm -f "$WEB" >/dev/null
}

upgrade_from_previous() {
  fresh_database
  echo "previous version: schema and data"
  migrate "$PREVIOUS"
  with_site "$PREVIOUS" write old
  echo "new version: migrate, read the old data, write"
  migrate "$NEW_IMAGE"
  with_site "$NEW_IMAGE" verify old write new
  echo "rollback: previous migration bundle, previous site on the new schema"
  docker exec "$PG" psql -U peekbox -c 'alter table "Orders" rename column "RecipientName" to "Broken"'
  migrate "$PREVIOUS"
  with_site "$PREVIOUS" verify new
}

pull_quietly "$APP_IMAGE@$PROD_APP_DIGEST" || { echo "cannot pull the production image (PROD_APP_DIGEST)" >&2; exit 1; }
upgrade_from_previous
echo "upgrade tested: $NEW_TAG from: $PROD_TAG"

if [ "${LAST_MAIN:-false}" = true ]; then
  # The newest commit before this one that published an image (a push that changes only docs publishes none).
  last=
  for sha in $(git rev-list -n 30 HEAD^); do
    if pull_quietly "$APP_IMAGE:${sha:0:12}"; then last=${sha:0:12}; break; fi
  done
  [ -n "$last" ] || { echo "no published image among the last 30 commits" >&2; exit 1; }
  if [ "$last" = "$PROD_TAG" ]; then
    echo "the last main build is the production one: nothing more to check"
  else
    upgrade_from_previous
    echo "also checked against the last main build $last"
  fi
fi
