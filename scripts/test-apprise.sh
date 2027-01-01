#!/usr/bin/env bash
# Disposable transport test. The default development and Identity stacks stay untouched.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
project=api/tests/Modules/Notifications/Wallow.Notifications.Tests
case "${1:-}" in
  "") ;;
  --managed) dotnet build "$project" --configuration Release ;;
  --managed-no-build) ;;
  *) echo "Usage: $0 [--managed|--managed-no-build]" >&2; exit 2 ;;
esac

run_id="$(openssl rand -hex 8)"
APPRISE_TEST_ADMIN_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_DB_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_SENDER_PASSWORD="$(openssl rand -hex 32)"
APPRISE_ROTATION_PASSWORD="$(openssl rand -hex 32)"
export APPRISE_ROTATION_PASSWORD APPRISE_TEST_ADMIN_PASSWORD APPRISE_TEST_DB_PASSWORD APPRISE_TEST_SENDER_PASSWORD
compose=(docker compose --env-file /dev/null --project-name "wallow-apprise-$run_id"
  --file docker/docker-compose.apprise.yml)

if [[ -n "${1:-}" ]]; then
  compose+=(--file docker/docker-compose.shared-email.yml --profile managed)
fi

fixture=$(mktemp -d)
cleanup() {
  if [[ -n ${snapshotter:-} ]]; then kill "$snapshotter" 2>/dev/null || true; fi
  rm -rf "$fixture"
  "${compose[@]}" down --volumes --timeout 10
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up --wait --wait-timeout 120
# Run on the private network using the Python runtime from the pinned API image.
"${compose[@]}" exec -T -e APPRISE_ROTATION_PASSWORD -e APPRISE_TEST_SENDER_PASSWORD -w /opt/apprise/webapp apprise python3 - "${1:+managed}" < scripts/ci/apprise_smoke.py

if [[ -n "${1:-}" ]]; then
  source scripts/notifications/rehearse.sh
  snapshot_before_send &
  snapshotter=$!
  "${compose[@]}" run --rm --no-deps -T -v "$fixture:/rehearsal" -v "$PWD/$project/bin/Release/net11.0:/tests:ro" \
    -e APPRISE_TEST_DB_PASSWORD -e APPRISE_ROTATION_PASSWORD -e APPRISE_TEST_SENDER_PASSWORD managed-test
  wait "$snapshotter"
  snapshotter=""
  rehearse_restore
fi
