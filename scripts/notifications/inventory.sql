-- Run after migrations against each database, with old writers and egress fenced.
-- Counts only. Do not export bodies, exception strings, recipients or job arguments.
\set ON_ERROR_STOP on
BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;
SET LOCAL row_security = off;
SET LOCAL search_path = pg_catalog;
SET LOCAL lock_timeout = '5s';

-- Distinguish operation receipts from per-destination work. Never add those totals.
WITH work (source, state, due, attempts, revision) AS (
    SELECT CASE WHEN operation_id IS NULL THEN 'direct-email' ELSE 'tenant-email' END,
           CASE WHEN operation_id IS NULL AND status = 'Sent' THEN 'RecordedOnly' ELSE status END,
           due_at, retry_count, route_revision FROM notifications.email_messages
    UNION ALL SELECT 'platform-email', status, due_at, retry_count, route_revision FROM notifications.platform_email_messages
    UNION ALL SELECT 'welcome-sms', status, due_at, attempts, route_revision FROM notifications.welcome_sms
    UNION ALL SELECT 'push-delivery', status, due_at, attempts, route_revision FROM notifications.push_deliveries
    UNION ALL SELECT 'push-operation', outcome, NULL, NULL, NULL FROM notifications.push_operations
    -- Older null/log providers returned success without contacting a provider.
    UNION ALL SELECT 'direct-sms', CASE
        WHEN status = 'Failed' AND failure_reason = 'provider-suppressed' THEN 'Suppressed'
        WHEN status = 'Failed' AND failure_reason = 'restore-quarantine' THEN 'Quarantined'
        WHEN status = 'Sent' THEN 'RecordedOnly' ELSE status END, NULL, retry_count, NULL FROM notifications.sms_messages
    -- Multiple devices can overwrite one direct push row. Even a final suppression needs review.
    UNION ALL SELECT 'direct-push', CASE
        WHEN status = 'Failed' AND failure_reason = 'delivery-unknown' THEN 'Unknown'
        WHEN status = 'Failed' AND failure_reason = 'provider-suppressed' THEN 'ReviewAggregate'
        WHEN status = 'Failed' AND failure_reason = 'restore-quarantine' THEN 'Quarantined'
        WHEN status IN ('Sent','Accepted') THEN 'RecordedOnly' ELSE status END, NULL, retry_count, NULL FROM notifications.push_messages
), sanitized AS (
    SELECT source, CASE WHEN state IN ('Pending','Claimed','Dispatching','Sent','Accepted','Suppressed',
        'Failed','Blocked','Partial','Unknown','RecordedOnly','Quarantined','ReviewAggregate') THEN state ELSE 'Unrecognized' END AS outcome,
           due, attempts, coalesce(left(encode(sha256(convert_to(revision,'UTF8')),'hex'),16),'unrouted') AS route
    FROM work
)
SELECT source, outcome, count(*) AS records, count(due) FILTER (WHERE outcome = 'Pending') AS scheduled,
       count(due) FILTER (WHERE outcome = 'Pending' AND attempts > 0) AS scheduled_after_attempt,
       count(due) FILTER (WHERE outcome IN ('Claimed','Dispatching')) AS leases,
       CASE WHEN grouping(route) = 1 THEN 'total' ELSE route END AS route_hash
FROM sanitized GROUP BY GROUPING SETS ((source, outcome), (source, outcome, route))
HAVING grouping(route) = 1 OR route <> 'unrouted'
ORDER BY source, outcome, route_hash;

SELECT count(*) AS email_operations_without_destinations
FROM notifications.email_operations o WHERE NOT EXISTS (
    SELECT FROM notifications.email_messages m WHERE m.tenant_id = o.tenant_id AND m.operation_id = o.id
);

-- Absent schemas are possible on first installation. Incomplete schemas fail closed.
SELECT to_regnamespace('wolverine') IS NOT NULL AS envelopes,
       to_regnamespace('hangfire') IS NOT NULL AS jobs \gset
\if :envelopes
SELECT 'incoming-outstanding' AS queue, count(*) AS records
FROM wolverine.wolverine_incoming_envelopes WHERE status IS DISTINCT FROM 'Handled'
UNION ALL SELECT 'outgoing', count(*) FROM wolverine.wolverine_outgoing_envelopes
UNION ALL SELECT 'dead-letters', count(*) FROM wolverine.wolverine_dead_letters;
\else
\echo Wolverine schema absent. Confirm first installation or locate the external store.
\endif
\if :jobs
SELECT 'queued-including-orphans' AS queue, count(*) AS records FROM hangfire.jobqueue
UNION ALL SELECT 'scheduled', count(*) FROM hangfire.job WHERE statename = 'Scheduled'
UNION ALL SELECT 'other-outstanding', count(*) FROM hangfire.job
    WHERE statename IS NULL OR statename NOT IN ('Scheduled','Deleted','Succeeded')
UNION ALL SELECT 'legacy-email-schedule-fields', count(*) FROM hangfire.hash WHERE key = 'recurring-job:retry-failed-emails'
UNION ALL SELECT 'legacy-email-schedule-entries', count(*) FROM hangfire.set WHERE key = 'recurring-jobs' AND value = 'retry-failed-emails';
\else
\echo Hangfire schema absent. Confirm first installation or locate the external store.
\endif
COMMIT;
