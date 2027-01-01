#!/usr/bin/env bash
# Sourced only by test-apprise.sh, inside a random Compose project on an internal network.
# Use a real pre-send dump, then run the production SQL against a different database.
pg() {
  "${compose[@]}" exec -T apprise-postgres "$@"
}

snapshot_before_send() {
  for _ in {1..420}; do
    if [[ -f $fixture/pending ]]; then
      pg createdb -U postgres restored
      pg pg_dump -U postgres wallow | pg psql -Xq -v ON_ERROR_STOP=1 -U postgres restored >/dev/null
      touch "$fixture/resume"
      return
    fi
    sleep 1
  done
  return 1
}

rehearse_restore() {
  local -a sql=(psql -XqAt -v ON_ERROR_STOP=1 -U postgres restored)
  local guard=scripts/notifications/guard.sql quarantine=scripts/notifications/quarantine.sql
  local -a controls=(-v mode=managed -v paused=false -v recovery=false)
  local count='SELECT count(*) FROM notifications.email_messages WHERE due_at IS NOT NULL'
  [[ $(pg "${sql[@]}" -c "$count") == 3 ]]
  pg "${sql[@]}" "${controls[@]}" < "$guard"
  [[ $(pg "${sql[@]}" -c "SELECT public.notification_ready('managed',false)") == t ]]
  [[ $(pg "${sql[@]}" -c "SELECT public.notification_ready('managed',true)") == f ]]
  # Fences must work even if someone clears both launcher flags.
  pg sh -ec 'printf "%064d\n" 1 > "$PGDATA/.wallow-restore"'
  expect_failure() {
    if pg "${sql[@]}" "$@" 2>/dev/null; then
      echo 'Notification fence unexpectedly allowed the operation' >&2
      return 1
    fi
  }
  expect_failure "${controls[@]}" < "$guard"
  [[ $(pg "${sql[@]}" -c "SELECT public.notification_ready('managed',false)") == f ]]
  expect_failure -v reconciled=yes -v revocations=no < "$quarantine"
  pg "${sql[@]}" -v reconciled=yes -v revocations=yes < "$quarantine"
  expect_failure -v reconciled=yes -v revocations=yes < "$quarantine"
  [[ $(pg "${sql[@]}" -c "$count") == 0 ]]
  [[ $(pg "${sql[@]}" -c "SELECT count(*) FROM notifications.email_messages WHERE status='Unknown' AND protected_recipient IS NULL AND body='[redacted]'") == 3 ]]
  pg "${sql[@]}" <<'SQL'
CREATE SCHEMA wolverine;
CREATE TABLE wolverine.wolverine_incoming_envelopes(status text);
CREATE TABLE wolverine.wolverine_outgoing_envelopes(id integer);
CREATE TABLE wolverine.wolverine_dead_letters(id integer);
INSERT INTO wolverine.wolverine_incoming_envelopes VALUES ('Incoming');
CREATE SCHEMA hangfire;
CREATE TABLE hangfire.job(statename text);
SQL
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE wolverine.wolverine_incoming_envelopes SET status='Handled'; INSERT INTO hangfire.job VALUES ('Enqueued')"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE hangfire.job SET statename='Deleted'; UPDATE notifications.email_messages SET operation_id=NULL,status='Failed' WHERE id=(SELECT id FROM notifications.email_messages LIMIT 1)"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE notifications.email_messages SET status='Unknown' WHERE operation_id IS NULL"
  pg "${sql[@]}" "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "INSERT INTO wolverine.wolverine_outgoing_envelopes VALUES (1)"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "TRUNCATE wolverine.wolverine_outgoing_envelopes"
  expect_failure "${controls[@]}" -v recovery=true < "$guard"
  pg sh -ec 'printf "%064d\n" 2 > "$PGDATA/.wallow-restore"'
  expect_failure "${controls[@]}" < "$guard"
  echo 'Verified pre-send restore, one-use acknowledgement, content erasure and queue fences'
}
