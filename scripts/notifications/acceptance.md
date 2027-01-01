# Approve one notification flow

Start with one environment, [registered flow](flows.csv), channel, account and
immutable route revision. Keep customer traffic paused. Only use an approved,
isolated test deployment with an explicit destination allowlist. Use the
[operator procedure](README.md) to identify both compatible builds and the
route hash. Prepare a fresh blocked record before testing.

**What the owner supplies** — Name the recovery owner and on-call team, select
the candidate and rollback release, approve a spending cap, expiry, throughput,
receipt latency and response budget. Assign each test identity to someone who
can confirm receipt. Provide access through the approved secret store. Never
put credentials, personal addresses, tokens, message text or live links in
tickets, repository files, console output or this record.

## Shared checks before a provider trial

1. **Private boundary (7.1).** On the deployment host run the [runtime
   inspection](../gateway/README.md#inspect-the-running-project) before and
   after attaching the paused API. Check certificate chain, hostname and
   renewal from the actual caller. Test firewall and DNS restrictions from
   each network. Only the approved relay may reach its assigned upstream.
   Check the host, edge, API, gateway and second application for bypasses.
   Reject cross-account credentials, wrong tags, unauthorized destinations,
   management, stateless calls and uploads with **zero** relay submissions.
   Record results in `boundary.txt` and `isolation.txt`. Document equivalent
   controls for each direct route.
2. **Recovery (7.5).** Repeat [the cutover and restore](README.md#fence-upgrade-and-rotate)
   on isolated copies of the actual deployment with a private sink. Prove
   old hosts cannot write or send. Verify retained keys, migration order,
   unknown outcomes, current revocations and the independent ledger for all
   tenants and producers. Keep missing sources fenced. Record the inventory,
   compatibility, restore and revocation reviews in separate files.
3. **Monitoring and data (7.3).** Apply [the data controls](privacy.md).
   Trace synthetic markers through storage, exports, retention, deletion and
   an encrypted backup restore. Exercise a noisy and a quiet tenant under
   approved quotas. Pause delivery, simulate an unavailable queue scan and
   a rejected or ambiguous submission. Verify the actual collector pages
   the assigned on-call person, who acknowledges and follows the recovery
   procedure. Measure acknowledgement time and validate alert recovery.
   Retain `privacy.txt`, `limits.txt` and `alert.txt`. Escalate a missing
   signal even when the last displayed queue was empty.

## Mobile trials (6.3 and 6.4)

Use separate signed-in test accounts and organizations. Start with one
eligible physical device for the primary account. Keep a second device
with another account as a negative control. Use the application or its
authenticated client with the correct organization selected.

1. Register using `POST /v1/push/devices`. Send numeric `platform` and the
   device SDK's current `token`. Use `0` for a single managed FCM registration
   (two parts separated by one colon, at most 1024 characters) or `1` for a
   64-hex-digit APNs token. Never convert tokens between platforms. Confirm
   one active registration with `GET /v1/push/devices` after repeating.
2. Use `POST /v1/push/send` with a unique synthetic title, body and
   `notificationType` of `Alert`. This targets the signed-in user's eligible
   registrations. Verify the intended device independently and observe the
   negative control through the full delivery window. A 204 can include
   suppression. Check opt-out and empty audiences with zero submissions.
3. Run separate foreground, background, offline then reconnect, expired
   token and rotation trials. Record each trial separately. Before logout,
   account change or token replacement, remove the old registration with
   `DELETE /v1/push/devices/{id}` in **every** enrolled organization.
   Verify conflicting active ownership returns 409, another owner's delete
   returns 404, and old accounts receive nothing after the switch. Verify
   stale feedback cannot retire a refreshed registration. Include permission
   revocation, restoration and provider credential rotation in `device.txt`.
4. **Android** — Verify the app's Firebase project and service account
   together. Observe successful OAuth refresh after expiry, then isolate a
   wrong-project attempt. Verify no receipt, no fallback to another project
   and no retry of an ambiguous request. Record this in `project.txt`.
5. **iPhone** — Check signing entitlement, team, bundle topic, APNs key and
   sandbox or production endpoint for the installed build. Verify the
   selected Gorush route and test the direct provider separately if retained.
   Test an environment mismatch using controlled credentials. Verify
   authentication after key rotation and denied old access. Record the
   result in `environment.txt`.

## Provider acceptance (7.6)

For **each** route, identify the previous traffic and recovery plan in
`continuity.txt`, including a documented empty baseline for a new flow.
Record an independent positive receipt, negative observation, elapsed
milliseconds and destination match in `receipt.txt`. Use one isolated
positive send for the record's receipt count. Keep all other lifecycle,
failure, throttling and recovery trials individually identifiable. Confirm
authorized failures, expiry and no duplicate after a lost acknowledgement
in `failure.txt`. A gateway 424 can mask provider acceptance. Hold unknown
outcomes for independent reconciliation and never infer device revocation
from that response.

| Channel | Additional independent proof |
| --- | --- |
| Email | Review actual envelope, SPF, DKIM and DMARC alignment in `authentication.txt`. Capture controlled bounce handling in `bounce.txt`. |
| SMS | Verify consent, STOP, opt-out suppression and destination ownership in `consent.txt`. Compare actual billed segments for GSM and Unicode to the approved cost in `segments.txt`. Keep disabled flows disabled. |
| FCM or APNs | Attach the physical device trials and platform-specific review above. Repeat for each retained direct route. |
| Web Push | Verify closed-tab receipt, offline delivery after more than 60 seconds, safe same-origin click, logout and unsubscribe in `device.txt`. Confirm the correct VAPID key and rotation in `signer.txt`. |

Stop and fence affected routes for wrong recipients, unauthorized sends,
duplicates, unexplained losses or leaked data. Record outstanding exceptions
and keep the release blocked. [Verify the record](README.md#verify-each-real-provider)
only after independent review. Retain sanitized evidence under restricted
access and record the approval separately. No script grants release approval.
