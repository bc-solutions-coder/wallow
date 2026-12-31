#!/usr/bin/env bash
# Disposable transport test. The default development and Identity stacks stay untouched.
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.."
run_id="$(openssl rand -hex 8)"
APPRISE_TEST_ADMIN_PASSWORD="$(openssl rand -hex 32)"
export APPRISE_TEST_ADMIN_PASSWORD
compose=(docker compose --env-file /dev/null --project-name "wallow-apprise-$run_id"
  --file docker/docker-compose.apprise.yml)

cleanup() {
  "${compose[@]}" down --volumes --timeout 10
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up --wait --wait-timeout 120
# Run on the private network using the Python runtime from the pinned API image.
"${compose[@]}" exec -T -w /opt/apprise/webapp apprise python3 - < scripts/ci/apprise_smoke.py
