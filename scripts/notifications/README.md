# Operate Wallow notifications

Operations owns deployment, the recovery ledger, backup keys and the global stop. The channel owner approves allowed recipients, capacity, expiry, provider evidence and the first controlled send. Security owns credentials, boundary review and disclosure response. Record named people in the restricted change ticket. A missing owner blocks activation.

## Account for existing work

Use [the flow register](flows.csv) as the starting point for each environment.
It records code-level decisions on the stated date. The evidence column points
to source tests in the Wallow checkout. Each owner must reconcile actual
tenants, accounts, active revisions, scheduled work, older installations and
supported forks in the restricted change record. Record the named owner, date
and next test there. A blocked flow needs evidence. A deliberately disabled
flow needs a new reviewed decision before testing live. Retained direct means
the implementation is still needed. None of these states grants live approval.
A verified flow requires controlled receipt and review of the shared safety gates.

After migrations, with writers stopped and provider access fenced, run the
[read-only inventory](inventory.sql) using a restricted connection to each
database. Use a role with visibility across tenants. Keep the result private.
Select the database through the local PostgreSQL service
configuration. Set `EVIDENCE` to the absolute path of a new directory under
restricted storage before running the following commands.

```sh
(
  set -euC
  umask 077
  : "${EVIDENCE:?Set EVIDENCE to a new restricted directory}"
  mkdir -- "$EVIDENCE"
  psql -X -v ON_ERROR_STOP=1 -f scripts/notifications/inventory.sql > "$EVIDENCE/inventory.txt"
)
```

If the query fails, discard the incomplete output and resolve the cause.
Repeat on the paused candidate and
after recovery. Retain each snapshot separately. Use the final reviewed counts
and the disposition of discrepancies in the signed change record.

| Observation | What to check before proceeding |
|---|---|
| `total` and route hash | The total includes unrouted records. Hash rows are subsets. Compare to the dashboard and the pinned route. A push operation can cover several device deliveries. An email operation without destinations can represent a suppressed audience. Never add those counts to deliveries. |
| `Pending`, `Claimed` or `Dispatching` | Only pending rows with due times count as scheduled. Check previous attempts separately from active leases. Confirm the original reader, sender and key are still authorized. A lost dispatch lease may mean the provider received the message. |
| `Unknown`, `Partial`, `ReviewAggregate` or `Unrecognized` | Hold the affected flow. Check individual attempts, provider receipts and the independent ledger. Several direct push commands can overwrite one legacy record. Even a final suppression cannot rule out a previous device attempt. Investigate unfamiliar values against the matching build. |
| `Accepted`, `RecordedOnly`, `Suppressed`, `Blocked` or `Quarantined` | Acceptance confirms a transport response only. Older direct providers could report success for a logged suppression. A quarantined row has no replay authority. Require independent proof of delivery. |
| Direct `Pending` or `Failed` | Stop for owner review. A failed SMTP call can have reached the relay. A proven local SMS suppression has no upstream attempt and is excluded from the failure fence. Use the isolated recovery procedure only for a restored database. Escalate unresolved active-store rows for reviewed reconciliation. |
| Queues, schedules and dead letters | Job and envelope counts include unrelated work and may overlap. Inspect the restricted dashboard and outbox. Check orphaned queues and pending schedules. A missing schema is expected only before first creation or in a separately inventoried store. Schedule fields count metadata entries. Both legacy email schedule counts must reach zero after the new host starts. |

A clean inventory cannot establish delivery. Keep the operator ledger separate
from a restorable backup. Shared immediate calls and legacy Identity sends may
lack a durable per-recipient outcome. Check caller and provider records too.

### Replay and troubleshooting

1. If nothing arrived, check module and mode, global pause, recovery marker, enqueue and dispatch switches, current consent and preferences. Compare the original tenant, purpose, policy, profile and revision with the authorized manifest. Check the gateway certificate, sender network, destination allowlist and downstream quota. Inspect counts and sanitized diagnostic codes only.
2. For an absent operation, prove the original authorized event committed, no send occurred and the replay window is still open. Use the original durable envelope and source ID through the owning workflow after fixing the cause. Confirm a single receipt. Do not edit queue state or mint a new ID to bypass deduplication. For expired links or codes use the normal authenticated recovery or sign-in process.
3. For an existing operation, let its compatible worker handle provably safe retries. Check suppression, blocked revisions and previous attempts. A generic 424, timeout, cancellation after submission or interrupted dispatch requires independent reconciliation. Preserve unknown outcomes even when the recipient reports no message. Obtain fresh authorization for any replacement. Never switch transport to resolve uncertainty.
4. If startup fails, keep egress fenced. Check the deployment guard, role permissions, restored key ring, pending fingerprints and operator acknowledgements. If a previous host recreates the retired email schedule, isolate it and verify the new host removes the schedule. The compatibility job can complete without sending mail.

### Retire a direct transport

Remove obsolete `Smtp:MaxRetries` and `PushSettings` overrides now. The direct
providers remain for the cases listed in the register. Browser Web Push still
needs per-device encryption and VAPID signing. Keep the SMTP adapter for direct
and mixed installations and historical Identity requests.

Before retirement, Operations and the channel owner must reconcile every
deployment, queue, fork and compatible rollback target. Prove the replacement
with controlled accounts, drain authorized work and hold every unknown. Security
then revokes the old gateway login and provider credential on every replica.
Verify denial with the old account under controlled conditions. Remove unused
adapters, packages, options, health checks and secret mounts together. Repeat
the clean installation and rollback checks with no retired secret available.
Handle transitional columns, keys and tables in a separate reviewed migration
only after reconciliation and the recovery retention window.

## Prepare a candidate

1. Keep egress denied and sends paused. Provision the [private gateway](../gateway/README.md) in a separate project for each environment and trust boundary. Freeze the approved list of controlled destinations. Verify the deployed TLS identity, isolated sender network, relay restrictions, service settings and operator firewall. A private Docker network alone cannot prevent an administrator or an unrestricted API from contacting providers directly.
2. Choose the deployment mode in `docker/.env.production`. Set both control flags explicitly. `disabled` denies external delivery. `direct` retains the legacy providers. `mixed` requires authenticated STARTTLS SMTP plus a managed selection. `managed` requires inquiry, Identity and shared email switches and omits SMTP credentials. Managed browser push still uses Wallow's VAPID transport. SMS and native push need separate enrollment. Direct SMTP uses one submission attempt. Startup removes the legacy email retry schedule in every mode. Previously queued jobs only warn. Review uncertain legacy submissions with independent evidence. Never use it as an automatic alternative to an uncertain managed send.
3. For managed or mixed, copy [the email example](routes.example.json) to restricted storage outside the checkout. Use a file readable only by the operator and the API container user. Set `NOTIFICATIONS_GATEWAY_ORIGIN` independently to the trusted TLS origin, such as `https://gateway.example.org:8443`. Set `NOTIFICATIONS_CONFIG_FILE` to that absolute host path. The example deliberately fails before replacement. Use the exact case shown, real tenant IDs, unique per-key gateway usernames and 32–255 character URL-safe passwords. A locked sender may serve several purposes for one tenant. Keep platform, tenant and application credentials separate. Do not put provider credentials in this file. The API reads it once. Inline managed settings alongside the file are rejected.
4. Review the entire tenant and purpose inventory against the [channel contracts](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/README.md). Missing combinations block that operation. Renew the inventory on onboarding. Put any additional channels in sibling `ManagedSms` or `ManagedPush` objects with `EnqueueEnabled`, `DispatchEnabled` and `Routes`. SMS requires one tenant sender, tag `sms`, E.164 `From`, positive `MaxSegments` and `DailySegmentLimit`. Native push requires the matching enrolled project or bundle, environment, profile, platform and revision. An empty push route list supports browser-only delivery. Never set `RejectsBeforeSendOn429` without proof of pre-send rejection.
5. Run `./wallow check VERSION` against the exact imported candidate. The isolated preflight validates configuration locally. Check database migration compatibility, private network membership, credentials and the controlled destination separately. Provider availability does not gate normal API startup. No automatic fallback is allowed.

## Fence, upgrade and rotate

1. Close provider egress outside the deployment. Stop every producer and worker, including unrelated hosts and old schedulers. Revoke old database and gateway credentials and verify sessions are gone. The launcher stops its own project only. Use `./wallow fence` for an incident. Keep the recovery switch closed until the incident owner has reviewed the interval.
2. Inventory tenant and platform tables, Wolverine inbox, outbox and dead letters and Hangfire jobs, including failed, orphaned and scheduled work. Inspect counts and protected evidence offline. Drain only provably unsent work through its original authorized reader, or quarantine it with an audit record. Do not purge business commands to pass the guard. `guard.sql` deliberately blocks even unrelated pending commands during cutover. Review the scope and clear the cause first.
3. Use two independently built, pinned releases that can read protected envelopes, legacy plaintext, protected mail and every managed status. Test them with the same restricted key ring and an isolated sink in both directions. Run the additive migrations before any new writes. Keep a previous compatible reader available. Earlier builds without the preflight or protected readers are unsafe rollback targets. A schema-compatible flag alone cannot prove compatibility.
4. Run `./wallow update VERSION` while paused. On the same build, apply file or pause changes with `./wallow apply-notifications`. Every explicit update scans legacy and queued work, even if the mode is unchanged. On restart the API verifies the database fence and compares pending fingerprints to the authorized file before resuming dispatch. During a send pause the API may still admit managed work. Expiry continues. The pause cannot recall a submission already in flight. Disabled direct calls report failure. Keep the gateway fenced until the new runtime, queue and access checks pass.
5. For email rotation, provision a **new immutable gateway key**, sender login and revision. Move the entire authorized older entry to `ManagedEmail.RetiringRoutes` and enroll the replacement under `Routes` or `PlatformRoutes`. Only previously pinned messages may use a retiring entry. Remove it after draining. A missing fingerprint blocks the old message. A disabled exact entry suppresses it. For SMS and push, drain before changing a route or hold the channel paused. A changed device, signer or native configuration cannot redirect a queued notification.
6. For rollback, fence egress again, pause all sends, reconcile attempts and leave new keys revoked or drain-only as appropriate. Keep the additive schema. Use `./wallow rollback --schema-compatible` only with a proven compatible build and current revocation inventory. A lost acknowledgement, expired dispatch lease, timeout or ambiguous 424 is **Unknown**. Investigate out of band and never replay it automatically.

### Exercise two compatible builds

In a trusted source checkout run
`./scripts/test-notification-upgrade.sh "$COMPATIBLE_SHA" "$CANDIDATE_SHA"`.
Use two reviewed commits with different Notifications implementations, the
pinned SDK, Git, Docker Compose, GnuPG and OpenSSL. Both commits execute code.
The script builds each archived revision with one external test driver, then
uses isolated workers, a common key ring, PostgreSQL, two locked Apprise
senders and Mailpit. It verifies the pinned queue, a rejected unsafe resume,
new routing, revoked access, a paused reversal, a lost acknowledgement and
an encrypted pre-send restore into a replacement database. Require the final
four-receipt assertion and successful cleanup.

This proves the managed email path for that pair. Repeat on the actual
deployment topology with its own trusted backup, key service, external
egress fence and independent source ledger. Preserve holds on operations
missing from the snapshot across every producer. Quarantine can only treat
rows present in the restored database. Keep producers stopped until those
holds are enforced and reviewed.

## Restore in isolation

A backup can precede a successful send. Restoring application data alone cannot recover provider history. Maintain an independent, access-controlled incident ledger with the backup time, receipt references, revocations, role and device changes and every producer since that point.

1. Fence the former deployment and all external egress, including the gateway and direct SMTP, browser push and SMS. Restore volumes on an isolated host with no API, schedulers or replicas running. Follow [data protection requirements](privacy.md). Restore the compatible key ring. Reapply current revocations and rotate credentials before any connection to another service.
2. Launcher archives mark the PostgreSQL data directory with a unique `.wallow-restore` and set both stop flags. A missing marker cannot distinguish an old or manual backup from an ordinary database. Before starting PostgreSQL on any such restore, write a **fresh** marker with `openssl rand -hex 32 > "$PGDATA/.wallow-restore"` as the data-directory owner. Never reuse a previously acknowledged marker. Do not copy authorization or route secrets from an old snapshot.
3. Start only the isolated database. Run the compatible migrations. Review all accounts, access, opt-outs, revoked profiles, externally accepted messages and queued operations since the snapshot, including commands whose receipts could be missing entirely. Reconcile Wolverine and Hangfire separately before starting any consumer. Preserve evidence. Avoid printing payloads.
4. With the recovery owner's sign-off, use an authenticated local psql session against the **restored** database. Run `psql -X -v ON_ERROR_STOP=1 -v reconciled=yes -v revocations=yes -f scripts/notifications/quarantine.sql`. This irreversible transaction quarantines all open deliveries, erases pending content, disables restored push configurations and invalidates registrations. It records the one-use marker. It never proves a non-send. Any new submission requires independent review and a new authorized operation.
5. Review counts. Run `psql -X -v ON_ERROR_STOP=1 -v mode=managed -v paused=true -v recovery=false -f scripts/notifications/guard.sql` with the selected mode. Set the recovery flag false only after it succeeds. Start paused, verify no egress and reconcile all discrepancies. Re-enroll devices and routes from current authority. Resume only approved channels and monitor the sink. A missing reconciliation record or an unsafe reader keeps the system fenced.

## Observe and respond

The `Wallow.Notifications` meter exports only channel, outcome and the first 16 lowercase hex digits of SHA-256 over the stored route fingerprint or push routing version. Use the same hash locally for incident correlation. Never export raw versions, tenant names, addresses, phone numbers, tokens or message bodies.

| Signal | Meaning and initial response |
| --- | --- |
| `wallow.notifications.submissions` and `wallow.notifications.duration` | Transport calls and seconds to response, including immediate shared email. Page Operations on any unknown or rejected authorization. Hold affected routes pending independent receipt evidence. |
| `wallow.notifications.deliveries` | Snapshot by status for the last day plus all open work and every unknown outcome, including older quarantined rows. Include suppressions before HTTP. Use the maximum per database across replicas. Investigate unexpected suppression with the channel owner. |
| `wallow.notifications.retries` | Extra reserved attempts in that snapshot. Alert on sustained growth or exhausted budgets. Only verified pre-send outcomes permit automated retries. |
| `wallow.notifications.oldest_pending` | Seconds since admission including claims, backoff and pauses. The first migration timestamps older SMS and platform rows at upgrade. Check that backlog independently. Page before the shortest expiry. Investigate missing telemetry and metric overflow separately. |
| `wallow.notifications.alerts` | Page on increases by route, channel and outcome. Deduplicate across replicas. Review persistent unknowns against the independent ledger. |
| `wallow.notifications.queue_ready` | Per-process gauge. One means a successful scan within three minutes. Zero indicates startup, a failed scan or stale data. Alert on zero or an absent series, including collector loss. Treat retained samples as stale. |

Each process runs one sequential worker per managed channel on a five-second timer, up to ten tenants per rotation batch, four messages per tenant and four platform messages. A separate four-slot immediate email limit rejects excess submissions before copying attachments. Aggregate across replicas and enforce provider quotas at ingress. Budget for a 10-second JSON timeout, 90-second shared upload timeout and one-minute durable lease. Maximum managed attempts are three, subject to earlier expiry. Agree on queue age, payload expiry, p95 receipt latency, recipient costs and aggregate concurrency before enabling any route. Load tests must cover both a busy tenant and a cold tenant.

Route the alert counter and readiness gauge to Operations. Exporters can remove log text. Locally look for `Notification review required`. A new or rising unknown or rejected count, or a pending queue at least 120 seconds old, emits a warning with the channel and hashed route. The worker rearms when the condition clears. Configure a shorter collector threshold when the agreed expiry budget requires it. A failed snapshot emits `Notification queue metrics unavailable`.

In a private rehearsal force a rejected credential, an ambiguous response, a retry and a paused queue. Verify the metrics, alert routing and operator acknowledgement. Capture the incident reference, recovery owner and observed time to intervene. A wrong recipient, unauthorized send, duplicate, or leaked data requires immediate external fencing and Security review.

## Verify each real provider

From a source checkout, follow the [isolated ZeptoMail pilot](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/zeptomail.md)
to exercise one guest status change. Keep the offline sink, sandbox provider
acceptance and a verified live receipt separate in the release record.

Keep the candidate blocked until a controlled account owner confirms a single independent receipt and a different destination confirms absence. Use a dedicated test recipient and the deployed allowlist. Evaluate authentication and bounces for email, explicit consent and billed segments for SMS, the correct device plus project, environment or signer for push. Exercise revocation, expiration, rate limits, failures, previous traffic continuity and recovery. A successful HTTP response alone cannot satisfy this step.

Use the checker for external channels only. For inbox and SSE, follow the
authorization, persistence and isolation tests in the register. Choose the
route identifier for each external record as follows.

- For managed queues, take the 16-character hash from the inventory or meter
  and the immutable revision from the authorized manifest. Verify the actual
  flow and tenant in the restricted ledger. Several policies can use one key.
- For immediate shared mail, use the `route` tag on the `shared-email`
  submission metric. There is no durable queue row. Verify the calling
  application's record and the relay receipt independently.
- For `Direct.*`, Operations assigns an immutable, nonsecret enrollment ID
  for the environment, application, tenant scope and provider account. Store
  the mapping in the restricted ledger. Assign a new revision for each
  configuration change. Compute the first 16 lowercase hex digits of SHA-256
  over the UTF-8 ID, a slash and revision with no trailing newline. For
  example, use `printf '%s/%s' "$ENROLLMENT_ID" "$REVISION" | sha256sum | cut -c1-16`.
  This operator identifier is separate from the managed meter. Never derive
  it from a destination, credential or device token.

Follow the [owner checklist](acceptance.md) for the evidence required by
each channel. Use the restricted directory created for the inventory above. Keep a separate
reviewed inventory copy outside the checkout for each environment, flow, route
and revision. Set `FLOW` to the exact register ID,
`CHANNEL` to its channel and both builds to full 40-character commit IDs.
Start from the deployed bundle root in Bash.

```bash
umask 077
test -s "${EVIDENCE:?use the restricted inventory directory}/inventory.txt" || exit 1
review=(python3 scripts/notifications/release.py "$EVIDENCE/release.json"
  --environment "$ENVIRONMENT" --build "$CANDIDATE_SHA" --rollback-build "$COMPATIBLE_SHA"
  --route "$ROUTE_HASH" --revision "$REVISION" --channel "$CHANNEL" --flow "$FLOW")
"${review[@]}" --prepare
```

The new record starts blocked and cannot overwrite an earlier assessment.
Supply a separate redacted review file per evidence key, for example
`inventory.txt` and `receipt.txt`. Each must be nonempty, distinct, a
regular file and at most 1 MiB. Run `"${review[@]}" --hashes` after review.
Copy the SHA-256 map into `evidence`. Enter actual results, including every
channel check, recovery owner, responding operator, measured latency and
acknowledgement against approved budgets. Resolve all exceptions before
clearing them. Run `"${review[@]}"` for the final offline check.

Refresh earlier records. Blocked flows can collect evidence. Disabled flows
cannot pass. The check verifies completeness, identity and file integrity.
It cannot authenticate evidence, prove approval, change a decision or enable
delivery. The recovery owner must approve independently. Keep unsupported
channels disabled and block every route affected by a shared failure.

## Repeat from a clean checkout

From the repository root with the pinned .NET SDK, Python 3.11+, OpenSSL and
Docker Compose, restore the solution and build Release. The scripts below use
disposable projects and synthetic identities. They do not require live keys.

```sh
dotnet restore api/Wallow.slnx
dotnet build api/Wallow.slnx -c Release --no-restore
python3 -m unittest discover -s scripts/ci -p 'test_notification*.py'
python3 scripts/test-notification-deployment.py --assembly api/src/Wallow.Api/bin/Release/net11.0/Wallow.Api.dll
./scripts/test-notification-boundary.sh
./scripts/test-apprise.sh --managed-no-build
./scripts/test-apprise-sms.sh --no-build
./scripts/test-apprise-push.sh --no-build
python3 scripts/test-zeptomail.py offline --no-build
./scripts/test-notification-journey.sh --no-build
./scripts/test-notification-journey.sh --identity-no-build
./scripts/run-tests.sh all
dotnet test api/Wallow.slnx -c Release --no-build --filter Category=CrossTenant
```

On every Apprise upgrade, update the API and core expectations and the
image digests in production, the disposable stack and the boundary test
together. Repeat all contracts, including the independent reports application.
Compare sender isolation, exact recipients, rejection behavior, unknown
outcomes, replay and recovery. Recheck live owners and device acceptance
before approving a new revision.
