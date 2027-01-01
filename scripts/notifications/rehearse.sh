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
  local inventory=scripts/notifications/inventory.sql report
  local count='SELECT count(*) FROM notifications.email_messages WHERE due_at IS NOT NULL'
  [[ $(pg "${sql[@]}" -c "$count") == 3 ]]
  report=$(pg "${sql[@]}" < "$inventory")
  grep -Fxq 'tenant-email|Pending|3|3|0|0|total' <<< "$report"
  grep -Eq '^tenant-email[|]Pending[|].*[|][0-9a-f]{16}$' <<< "$report"
  grep -q 'Wolverine schema absent' <<< "$report"
  pg "${sql[@]}" <<'SQL'
INSERT INTO notifications.sms_messages(id,tenant_id,to_phone_number,body,status,retry_count,failure_reason,created_at)
SELECT gen_random_uuid(),gen_random_uuid(),'[redacted]','[redacted]',state,1,reason,now()
FROM (VALUES ('Sent',NULL), ('Failed','provider-suppressed')) AS sample(state,reason);
SQL
  pg "${sql[@]}" "${controls[@]}" < "$guard"
  [[ $(pg "${sql[@]}" -c "SELECT public.notification_ready('managed',false)") == t ]]
  [[ $(pg "${sql[@]}" -c "SELECT public.notification_ready('managed',true)") == f ]]
  expect_failure() {
    if pg "${sql[@]}" "$@" 2>/dev/null; then
      echo 'Notification fence unexpectedly allowed the operation' >&2
      return 1
    fi
  }
  pg "${sql[@]}" -c "UPDATE notifications.sms_messages SET status='Failed' WHERE status='Sent'"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE notifications.sms_messages SET status='Sent' WHERE failure_reason IS NULL"
  pg "${sql[@]}" <<'SQL'
INSERT INTO notifications.push_messages(id,tenant_id,recipient_id,title,body,status,retry_count,failure_reason,created_at)
VALUES (gen_random_uuid(),gen_random_uuid(),gen_random_uuid(),'[redacted]','[redacted]','Failed',1,'provider-suppressed',now());
SQL
  expect_failure "${controls[@]}" < "$guard"
  report=$(pg "${sql[@]}" < "$inventory")
  grep -Fxq 'direct-push|ReviewAggregate|1|0|0|0|total' <<< "$report"
  pg "${sql[@]}" -c "UPDATE notifications.push_messages SET status='Accepted',failure_reason='delivery-unknown'"
  expect_failure "${controls[@]}" < "$guard"
  report=$(pg "${sql[@]}" < "$inventory")
  grep -Fxq 'direct-push|Unknown|1|0|0|0|total' <<< "$report"
  # Fences must work even if someone clears both launcher flags.
  pg sh -ec 'printf "%064d\n" 1 > "$PGDATA/.wallow-restore"'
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
CREATE TABLE hangfire.jobqueue(id integer);
CREATE TABLE hangfire.hash(key text);
CREATE TABLE hangfire.set(key text, value text);
INSERT INTO hangfire.job VALUES ('Scheduled');
INSERT INTO hangfire.jobqueue VALUES (1);
INSERT INTO hangfire.hash VALUES ('recurring-job:retry-failed-emails');
INSERT INTO hangfire.set VALUES ('recurring-jobs','retry-failed-emails');
INSERT INTO wolverine.wolverine_dead_letters VALUES (1);
SQL
  report=$(pg "${sql[@]}" < "$inventory")
  local row
  for row in 'direct-push|Quarantined|1|0|0|0|total' 'direct-sms|RecordedOnly|1|0|0|0|total' 'direct-sms|Suppressed|1|0|0|0|total' \
    'tenant-email|Unknown|3|0|0|0|total' 'scheduled|1' 'dead-letters|1' 'queued-including-orphans|1' \
    'incoming-outstanding|1' 'legacy-email-schedule-fields|1' 'legacy-email-schedule-entries|1'; do
    grep -Fxq "$row" <<< "$report"
  done
  echo 'Verified read-only delivery, unknown, retry schedule, job and envelope inventory'
  pg "${sql[@]}" -c "TRUNCATE hangfire.jobqueue, hangfire.job, wolverine.wolverine_dead_letters"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE wolverine.wolverine_incoming_envelopes SET status='Handled'; INSERT INTO hangfire.job VALUES ('Enqueued')"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE hangfire.job SET statename='Deleted'; UPDATE notifications.email_messages SET operation_id=NULL,status='Failed' WHERE id=(SELECT id FROM notifications.email_messages LIMIT 1)"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "UPDATE notifications.email_messages SET status='Unknown' WHERE operation_id IS NULL"
  pg "${sql[@]}" "${controls[@]}" < "$guard"
  # A partial queue schema must fail the same way as the inventory.
  local table
  for table in hangfire.job hangfire.jobqueue hangfire.hash hangfire.set wolverine.wolverine_dead_letters; do
    pg "${sql[@]}" -c "ALTER TABLE $table RENAME TO missing_table"
    expect_failure "${controls[@]}" < "$guard"
    pg "${sql[@]}" -c "ALTER TABLE ${table%.*}.missing_table RENAME TO ${table#*.}"
  done
  pg "${sql[@]}" -c "INSERT INTO wolverine.wolverine_outgoing_envelopes VALUES (1)"
  expect_failure "${controls[@]}" < "$guard"
  pg "${sql[@]}" -c "TRUNCATE wolverine.wolverine_outgoing_envelopes"
  expect_failure "${controls[@]}" -v recovery=true < "$guard"
  pg sh -ec 'printf "%064d\n" 2 > "$PGDATA/.wallow-restore"'
  expect_failure "${controls[@]}" < "$guard"
  echo 'Verified pre-send restore, one-use acknowledgement, content erasure and queue fences'
}
