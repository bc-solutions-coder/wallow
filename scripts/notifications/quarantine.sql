-- Irreversible. Execute only on an isolated restore, after reconciliation and
-- reapplying revocations. Do not infer non-delivery from a snapshot.
\set ON_ERROR_STOP on
BEGIN;
CREATE TABLE IF NOT EXISTS public.notification_restore_ack (
    token text PRIMARY KEY, reconciled_at timestamptz NOT NULL DEFAULT now()
);
CREATE TEMP TABLE review ON COMMIT DROP AS SELECT :'reconciled' AS reconciled, :'revocations' AS revocations;
DO $recovery$
DECLARE
    marker text := btrim(pg_read_file('.wallow-restore', 0, 128, true), E'\r\n');
BEGIN
    IF marker IS NULL OR marker !~ '^[a-f0-9]{64}$' OR
       NOT EXISTS (SELECT FROM review WHERE reconciled = 'yes' AND revocations = 'yes') THEN
        RAISE EXCEPTION 'Isolated marked snapshot and recovery owner acknowledgements required';
    END IF;
    -- A second run must never touch fresh deliveries.
    INSERT INTO public.notification_restore_ack(token) VALUES (marker);
    IF to_regclass('public.notification_deployment') IS NOT NULL THEN
        UPDATE public.notification_deployment SET paused = true;
    END IF;

    UPDATE notifications.email_messages
        SET status = 'Unknown', failure_reason = 'restore-quarantine', due_at = NULL, version = gen_random_uuid(),
            protected_recipient = NULL, to_address = NULL, from_address = NULL, subject = '[redacted]', body = '[redacted]'
        WHERE due_at IS NOT NULL OR (operation_id IS NULL AND status IN ('Pending','Failed'));
    UPDATE notifications.platform_email_messages
        SET status = 'Unknown', failure_reason = 'restore-quarantine', due_at = NULL, version = gen_random_uuid(), protected_destination = ''
        WHERE due_at IS NOT NULL;
    UPDATE notifications.welcome_sms
        SET status = 'Unknown', reason = 'restore-quarantine', due_at = NULL, version = gen_random_uuid(), protected_payload = NULL
        WHERE due_at IS NOT NULL;
    UPDATE notifications.push_deliveries
        SET status = 'Unknown', reason = 'restore-quarantine', due_at = NULL, version = gen_random_uuid()
        WHERE due_at IS NOT NULL;
    UPDATE notifications.push_operations
        SET outcome = 'Unknown', protected_payload = NULL, version = gen_random_uuid() WHERE outcome = 'Pending';
    UPDATE notifications.sms_messages SET to_phone_number = '[redacted]', from_phone_number = NULL, body = '[redacted]', status = 'Failed',
        failure_reason = CASE WHEN status = 'Failed' AND failure_reason = 'provider-suppressed'
            THEN 'provider-suppressed' ELSE 'restore-quarantine' END
        WHERE status IN ('Pending','Failed');
    UPDATE notifications.push_messages SET title = '[redacted]', body = '[redacted]', click_path = NULL, status = 'Failed', failure_reason = 'restore-quarantine'
        WHERE status IN ('Pending','Failed') OR failure_reason = 'delivery-unknown';
    -- Device ownership, subscription keys and enabled profiles can all have changed after backup.
    UPDATE notifications.tenant_push_configurations SET is_enabled = false, routing_version = gen_random_uuid();
    UPDATE notifications.device_registrations SET is_active = false, generation = gen_random_uuid() WHERE is_active;
END
$recovery$;
COMMIT;
