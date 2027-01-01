-- Run after migrations, with all previous writers fenced. A failed guard must
-- never be treated as an instruction to delete a message or try another channel.
\set ON_ERROR_STOP on
BEGIN;
CREATE TABLE IF NOT EXISTS public.notification_deployment (
    singleton boolean PRIMARY KEY CHECK (singleton),
    mode text NOT NULL,
    paused boolean NOT NULL
);
CREATE TABLE IF NOT EXISTS public.notification_restore_ack (
    token text PRIMARY KEY, reconciled_at timestamptz NOT NULL DEFAULT now()
);
CREATE TEMP TABLE controls ON COMMIT DROP AS SELECT :'mode' AS mode, :'paused' AS paused, :'recovery' AS recovery;
DO $guard$
DECLARE
    c record;
    marker text := btrim(pg_read_file('.wallow-restore', 0, 128, true), E'\r\n');
BEGIN
    SELECT * INTO STRICT c FROM controls;
    IF c.mode NOT IN ('disabled','direct','mixed','managed') OR c.paused NOT IN ('true','false') OR c.recovery <> 'false' THEN
        RAISE EXCEPTION 'Invalid controls or recovery pending';
    END IF;
    IF marker IS NOT NULL AND (marker !~ '^[a-f0-9]{64}$' OR
        NOT EXISTS (SELECT FROM public.notification_restore_ack WHERE token = marker)) THEN
        RAISE EXCEPTION 'Unreconciled snapshot. Keep egress fenced and run the recovery procedure';
    END IF;
    -- Fail before any process starts against a partially migrated database.
    PERFORM operation_id, protected_recipient, due_at FROM notifications.email_messages LIMIT 0;
    PERFORM queued_at FROM notifications.platform_email_messages LIMIT 0;
    PERFORM queued_at FROM notifications.welcome_sms LIMIT 0;
    PERFORM route_revision FROM notifications.push_deliveries LIMIT 0;
    -- Every explicit update can change purpose selection or unresolved commands,
    -- even within the same mode. Ordinary API restarts only verify the fence below.
    LOCK TABLE public.notification_deployment IN EXCLUSIVE MODE;
    -- Scan the entire store, including tenants that cannot currently sign in.
    IF EXISTS (SELECT FROM notifications.email_messages WHERE operation_id IS NULL AND status IN ('Pending','Failed'))
       OR EXISTS (SELECT FROM notifications.sms_messages WHERE status = 'Pending'
            OR (status = 'Failed' AND failure_reason IS DISTINCT FROM 'restore-quarantine'
                AND failure_reason IS DISTINCT FROM 'provider-suppressed'))
       OR EXISTS (SELECT FROM notifications.push_messages WHERE status IN ('Pending','Failed') AND failure_reason IS DISTINCT FROM 'restore-quarantine') THEN
        RAISE EXCEPTION 'Reconcile outstanding and orphaned legacy deliveries before cutover';
    END IF;
    IF c.mode = 'direct' AND c.paused = 'false' AND (
        EXISTS (SELECT FROM notifications.email_messages WHERE operation_id IS NOT NULL AND due_at IS NOT NULL)
        OR EXISTS (SELECT FROM notifications.platform_email_messages WHERE due_at IS NOT NULL)
        OR EXISTS (SELECT FROM notifications.welcome_sms WHERE due_at IS NOT NULL)
        OR EXISTS (SELECT FROM notifications.push_deliveries WHERE due_at IS NOT NULL)) THEN
        RAISE EXCEPTION 'Managed deliveries would be stranded. Resume with a compatible reader';
    END IF;
    -- A fresh install can precede the first creation of the job and envelope schemas.
    -- Do not try to interpret encrypted bodies or discard unrelated work automatically.
    IF to_regclass('wolverine.wolverine_incoming_envelopes') IS NOT NULL
        OR to_regclass('wolverine.wolverine_outgoing_envelopes') IS NOT NULL
        OR to_regclass('wolverine.wolverine_dead_letters') IS NOT NULL THEN
        IF EXISTS (SELECT FROM wolverine.wolverine_incoming_envelopes WHERE status IS DISTINCT FROM 'Handled')
            OR EXISTS (SELECT FROM wolverine.wolverine_outgoing_envelopes)
            OR EXISTS (SELECT FROM wolverine.wolverine_dead_letters) THEN
            RAISE EXCEPTION 'Review queued commands and dead letters before cutover';
        END IF;
    END IF;
    IF to_regclass('hangfire.jobqueue') IS NOT NULL THEN
        IF EXISTS (SELECT FROM hangfire.jobqueue) THEN
            RAISE EXCEPTION 'Review pending and orphaned job queue entries';
        END IF;
    END IF;
    IF to_regclass('hangfire.job') IS NOT NULL THEN
        IF EXISTS (SELECT FROM hangfire.job WHERE statename IS NULL OR statename NOT IN ('Deleted','Succeeded')) THEN
            RAISE EXCEPTION 'Reconcile outstanding scheduled, failed and active jobs before cutover';
        END IF;
    END IF;
    INSERT INTO public.notification_deployment VALUES (true, c.mode, c.paused::boolean)
    ON CONFLICT (singleton) DO UPDATE SET mode = excluded.mode, paused = excluded.paused;
END
$guard$;
-- Recheck on every API restart, even when Compose does not recreate this job.
CREATE OR REPLACE FUNCTION public.notification_ready(expected_mode text, expected_pause boolean)
RETURNS boolean LANGUAGE sql SET search_path = pg_catalog AS $ready$
    WITH snapshot AS (
        SELECT btrim(pg_read_file('.wallow-restore', 0, 128, true), E'\r\n') AS marker
    )
    SELECT EXISTS (
        SELECT FROM public.notification_deployment, snapshot
        WHERE singleton AND mode = expected_mode AND paused = expected_pause
          AND (marker IS NULL OR EXISTS (SELECT FROM public.notification_restore_ack WHERE token = marker))
    )
$ready$;
COMMIT;
