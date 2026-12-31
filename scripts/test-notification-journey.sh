#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
project=api/tests/Wallow.Api.Tests
identity=false
case "${1:-}" in
  "") dotnet build "$project" --configuration Release ;;
  --no-build) ;;
  --identity) identity=true; dotnet build "$project" --configuration Release ;;
  --identity-no-build) identity=true ;;
  *) echo "Usage: $0 [--no-build|--identity|--identity-no-build]" >&2; exit 2 ;;
esac

run_id="$(openssl rand -hex 8)"
APPRISE_TEST_ADMIN_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_SENDER_PASSWORD="$(openssl rand -hex 32)"
export APPRISE_TEST_ADMIN_PASSWORD APPRISE_TEST_SENDER_PASSWORD
compose=(docker compose --env-file /dev/null -p "wallow-journey-$run_id"
  -f docker/docker-compose.test.yml -f docker/docker-compose.apprise.yml
  -f docker/docker-compose.notification-journey.yml --profile journey)
fixture="$(mktemp -d)"
if "$identity"; then touch "$fixture/identity"; fi
cleanup() {
  local result=$?
  if [[ -n "${watcher:-}" ]]; then kill "$watcher" 2>/dev/null || true; fi
  if [[ -n "${probe:-}" ]]; then docker rm -f "$probe" >/dev/null || true; fi
  if [[ -n "${runner:-}" ]]; then docker rm -f "$runner" >/dev/null || true; fi
  "${compose[@]}" down --volumes --timeout 5 || result=$?
  rm -rf "$fixture" "$fixture.key"
  exit "$result"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj /CN=probe -addext subjectAltName=DNS:probe \
  -keyout "$fixture.key" -out "$fixture/probe.crt" 2>/dev/null
"${compose[@]}" up --wait --wait-timeout 150 postgres valkey mailpit apprise-mailpit apprise
"${compose[@]}" cp scripts/ci/apprise_smoke.py apprise:/opt/apprise/webapp/apprise_smoke.py
"${compose[@]}" exec -T -e APPRISE_TEST_SENDER_PASSWORD -w /opt/apprise/webapp apprise \
  python3 -c 'import apprise_smoke; apprise_smoke.provision()'
probe=$("${compose[@]}" run -d --no-deps --use-aliases -v "$fixture:/fixture" -v "$fixture.key:/probe.key:ro" -e APPRISE_TEST_SENDER_PASSWORD probe)
runner=$("${compose[@]}" run -d --no-deps -v "$fixture:/fixture" -v "$PWD/$project/bin/Release/net11.0:/tests:ro" \
  -v "$PWD/api/src/Wallow.Api:$PWD/api/src/Wallow.Api:ro" -e APPRISE_TEST_SENDER_PASSWORD journey)
if "$identity"; then
  docker exec "$runner" dotnet vstest /tests/Wallow.Api.Tests.dll \
    --TestCaseFilter:Fixture=IdentityMailJourney -- RunConfiguration.TreatNoTestsAsError=true
  test -s "$fixture/verified"
  exit 0
fi
(
  until [[ -f "$fixture/stop" ]]; do sleep 0.5; done
  "${compose[@]}" stop --timeout 5 apprise
  touch "$fixture/stopped"
) &
watcher=$!
# A fresh test process must recover the committed pre-send claim from PostgreSQL.
for marker in restart.json verified; do
  docker exec "$runner" dotnet vstest /tests/Wallow.Api.Tests.dll \
    --TestCaseFilter:Fixture=NotificationJourney -- RunConfiguration.TreatNoTestsAsError=true
  test -s "$fixture/$marker"
done
wait "$watcher"
watcher=""
