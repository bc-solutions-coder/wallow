#!/usr/bin/env bash
# Private helper for test-notification-upgrade.sh. Never accepts a database or provider URL.
set -euo pipefail
umask 077
workspace=$1
old=$2
new=$3
[[ $old =~ ^[a-f0-9]{40}$ && $new =~ ^[a-f0-9]{40}$ && $old != "$new" ]]
work=$(mktemp -d)
project="wallow-upgrade-$(openssl rand -hex 10)"
compose=(docker compose --env-file /dev/null -p "$project" -f docker/docker-compose.apprise.yml --profile managed)
cleanup() {
  local result=$?
  "${compose[@]}" down -v --remove-orphans --timeout 5 || result=1
  rm -rf "$work" || result=1
  exit "$result"
}
APPRISE_TEST_ADMIN_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_SENDER_PASSWORD="$(openssl rand -hex 32)"
APPRISE_ROTATION_PASSWORD="$(openssl rand -hex 32)"
APPRISE_TEST_DB_PASSWORD="$(openssl rand -hex 32)"
export APPRISE_TEST_ADMIN_PASSWORD APPRISE_TEST_SENDER_PASSWORD APPRISE_ROTATION_PASSWORD APPRISE_TEST_DB_PASSWORD
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
mkdir "$work/keys" "$work/proof" "$work/gnupg"
export GNUPGHOME="$work/gnupg"
openssl rand -hex 32 > "$work/pass"
pg() { "${compose[@]}" exec -T apprise-postgres "$@"; }
sql() { pg psql -XqAt -U postgres -v ON_ERROR_STOP=1 wallow "$@"; }
fence() {
  sql -v mode=managed -v paused="$1" -v recovery=false < scripts/notifications/guard.sql
}
run_step() {
  local step=$1 revision=$2
  echo "Rehearsing $step on $revision"
  # Each step exits before the next worker can use the store. Only the key
  # ring and PostgreSQL state survive. Neither release can reach the Internet.
  "${compose[@]}" run --rm --no-deps -T -v "$workspace/bin-$revision:/tests:ro" \
    -v "$work/keys:/root/.aspnet/DataProtection-Keys" -v "$work/proof:/proof" \
    -e APPRISE_TEST_DB_PASSWORD -e APPRISE_TEST_SENDER_PASSWORD -e APPRISE_ROTATION_PASSWORD \
    -e WALLOW_STEP="$step" -e WALLOW_BUILD="$revision" managed-test \
    dotnet vstest /tests/Wallow.Notifications.Tests.dll --TestCaseFilter:Fixture=Upgrade \
    -- RunConfiguration.TreatNoTestsAsError=true
  [[ $(cat "$work/proof/$step") == "$revision" ]]
}
gateway() {
  "${compose[@]}" exec -T -e APPRISE_ROTATION_PASSWORD -e APPRISE_TEST_SENDER_PASSWORD \
    -w /opt/apprise/webapp apprise python3 - "$1" <<'PY'
import os
import sys
from apprise_smoke import ROUTE, api, check, http, API, provision
if sys.argv[1] == "create":
    provision()
    provision("wallowv2", ROUTE.replace("notifications@example.org", "next@example.org"),
              ("next", os.environ["APPRISE_ROTATION_PASSWORD"]))
else:
    admin = (os.environ["APPRISE_USER"], os.environ["APPRISE_PASSWORD"])
    if sys.argv[1] == "revoke":
        api("/del/wallowtest", admin, {}, expected=204)
    check(not api("/auth/wallowtest", admin)["username"], "Old sender still authorized")
    response = http.post(API + "/notify/wallowtest", timeout=10, allow_redirects=False,
                         auth=("wallow", os.environ["APPRISE_TEST_SENDER_PASSWORD"]),
                         json={"tag":"email","body":"denied","template":{"recipient":"blocked@example.org"}})
    check(response.status_code in (401, 403, 404), "Retired sender was not rejected")
PY
}

"${compose[@]}" up -d --wait --wait-timeout 120
"${compose[@]}" cp scripts/ci/apprise_smoke.py apprise:/opt/apprise/webapp/apprise_smoke.py
gateway create
run_step seed "$old"
# Capture a real pre-send snapshot. No plaintext dump or key enters an artifact.
pg pg_dump -U postgres wallow | gpg --batch --pinentry-mode loopback --passphrase-fd 3 \
  3<"$work/pass" --symmetric --cipher-algo AES256 -o "$work/snapshot.gpg"
# Migrate while workers and producers are stopped, before querying new columns.
run_step migrate "$new"
fence true
run_step check "$new"
fence false
run_step forward "$new"
fence true
gateway revoke
# Roll back the binary, never the credentials or route configuration.
run_step paused "$old"
fence false
run_step rollback "$old"
fence true
gateway verify

# Keep an external, non-payload ledger across database replacement. Every
# producer is fenced here. Real operators also need independent provider
# receipts and every producer's records, even if the old DB is unavailable.
ledger() {
  sql -c "SELECT o.tenant_id,o.purpose,o.source_id,m.status
    FROM notifications.email_operations o JOIN notifications.email_messages m
    ON o.tenant_id=m.tenant_id AND o.id=m.operation_id" | LC_ALL=C sort
}
ledger > "$work/ledger"
[[ $(grep -c '|Accepted$' "$work/ledger") == 3 && $(grep -c '|Unknown$' "$work/ledger") == 1 ]]

# Replace only this random project's own disposable PostgreSQL container and
# anonymous volume. The restored server has a new data directory and marker.
"${compose[@]}" rm --stop --force --volumes apprise-postgres
"${compose[@]}" up -d --wait --wait-timeout 120 apprise-postgres
pg createdb -U postgres wallow
pg sh -ec 'printf "%s\n" "$1" > "$PGDATA/.wallow-restore"' sh "$(openssl rand -hex 32)"
gpg --batch --pinentry-mode loopback --passphrase-fd 3 3<"$work/pass" \
  --decrypt "$work/snapshot.gpg" | sql >/dev/null
run_step migrate-restore "$new"
if fence false 2>/dev/null; then echo 'Unreviewed snapshot resumed' >&2; exit 1; fi
[[ $(sql -c "SELECT count(*) FROM notifications.email_messages WHERE due_at IS NOT NULL") == 1 ]]
gateway verify
ledger > "$work/restored"
# Retain the source keys only. The existing pre-snapshot row is quarantined
# below. Later absent operations must never be republished from other stores.
cut -d '|' -f1-3 "$work/ledger" > "$work/previous-keys"
cut -d '|' -f1-3 "$work/restored" > "$work/restored-keys"
LC_ALL=C comm -23 "$work/previous-keys" "$work/restored-keys" > "$work/hold"
[[ $(wc -l < "$work/previous-keys") == 4 && $(wc -l < "$work/restored-keys") == 1 ]]
[[ $(LC_ALL=C sort -u "$work/hold" | wc -l) == 3 ]]
echo "Three post-snapshot source keys held outside the restored store. Keep their producers fenced."
sql -v reconciled=yes -v revocations=yes < scripts/notifications/quarantine.sql
fence true
if sql -v reconciled=yes -v revocations=yes < scripts/notifications/quarantine.sql 2>/dev/null; then
  echo 'Repeated acknowledgement accepted' >&2; exit 1
fi
fence false
run_step restored "$new"
echo "Verified forward and reverse handover, revoked sender, encrypted restore and exactly four independent receipts."
