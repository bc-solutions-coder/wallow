#!/usr/bin/env bash
# Run the push adapters and worker against PostgreSQL and the pinned gateway on an internal network.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
project=api/tests/Modules/Notifications/Wallow.Notifications.Tests
case "${1:-}" in
  "") dotnet build "$project" --configuration Release ;;
  --no-build) ;;
  *) echo "Usage: $0 [--no-build]" >&2; exit 2 ;;
esac

APPRISE_TEST_ADMIN_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_DB_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_SENDER_PASSWORD="$(openssl rand -hex 32)"
export APPRISE_TEST_ADMIN_PASSWORD APPRISE_TEST_DB_PASSWORD APPRISE_TEST_SENDER_PASSWORD
compose=(docker compose --env-file /dev/null --project-name "wallow-push-$(openssl rand -hex 8)"
  --file docker/docker-compose.apprise.yml --file docker/docker-compose.apprise-push.yml --profile managed)

cleanup() {
  "${compose[@]}" down --volumes
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

"${compose[@]}" up --wait --wait-timeout 120
"${compose[@]}" exec -T -e APPRISE_TEST_SENDER_PASSWORD apprise python3 -m apprise_push provision
"${compose[@]}" run --rm --no-deps -T -v "$PWD/$project/bin/Release/net11.0:/tests:ro" \
  -e APPRISE_TEST_DB_PASSWORD -e APPRISE_TEST_SENDER_PASSWORD managed-test
"${compose[@]}" exec -T -e APPRISE_TEST_SENDER_PASSWORD apprise python3 -m apprise_push revoke
