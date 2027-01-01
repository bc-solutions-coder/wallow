# Notification content and retention

Operations and Security should approve retention, storage encryption, backup access and
the maximum time between a failed sweep and remediation before any live route is enabled.
The defaults below describe the application. They do not set the retention policies of
mailboxes, carriers, gateway hosts, browser endpoints or backup services.

## What the application keeps

| Store | Content and deletion |
|---|---|
| Tenant email | The [queue](../../api/src/Modules/Notifications/Wallow.Notifications/Delivery/ManagedEmailQueue.cs) protects the mailbox, policy, subject and HTML together. Identity operations carry a reference and never queue a rendered credential. The earlier of the issuer deadline and 24 hours after the event bounds new work. Terminal outcomes discard the snapshot. |
| Platform email | The protected destination expires at the earlier of the issuance deadline and 24 hours after the event. The terminal receipt keeps an empty destination. |
| Welcome SMS and managed push | Protected content expires 24 hours after the original event. SMS erases it on completion. Push erases it after all devices reach a terminal state. |
| Direct providers | SMTP protects the stored payload and erases it after the first terminal result or on expiry. Historical payloads still need secure retention and reconciliation. SMS keeps a redacted receipt. Push protects the title, body and click path in the body column. There are no automatic SMTP retries. Direct push delivery stops at 24 hours. |
| Wolverine local JSON | The [host serializer](../../api/src/Shared/Wallow.Shared.Infrastructure.Core/Messaging/ProtectedMessageStorage.cs) protects new default JSON messages, including durable inbox and outbox bodies. A dead letter retains the protected bytes and a sanitized exception message. The installed Wolverine version expires new dead letters after ten days by default. Inspect the database expiry column when changing versions. |
| Shared email and attachments | Immediate submission uses memory. The managed upload clears its temporary byte copy when it completes. No attachment is written to the delivery database. |

The [retention worker](../../api/src/Modules/Notifications/Wallow.Notifications/Delivery/NotificationRetentionWorker.cs)
runs every minute while the module is running, including during a dispatch pause.
It visits up to ten tenants per queue and processes up to 100 rows per selected
tenant and queue per pass, plus a batch of up to 100 platform emails. Allow additional
passes for backlogs. A current lease postpones cleanup. An interrupted attempt becomes
`Unknown` after its lease lapses. Expired unsent work becomes `Suppressed`.
Investigate any `Notification retention sweep failed` log entry and check the queue
until expired work has been removed. A stopped host cannot sweep.

Erasure leaves operational receipts, timestamps, statuses, routing versions and the
keys required for replay detection. Keep these through the replay window and recovery
interval. The original business record, in-app inbox, device registrations and user
preferences have separate lifecycles. Protect those databases and access paths too.
Deleting a column value does not erase old database pages, WAL, replicas or snapshots.

## Before upgrades and restores

1. Fence all older producers and readers. Inventory every tenant and the platform
   queue. Reconcile failed jobs, legacy plaintext rows and all old Wolverine envelopes,
   including dead letters with a null expiry. The legacy JSON and email readers support
   controlled drain. Tenant email without an original deadline expires 24 hours after
   enqueue. Existing stored rows and malformed or unreadable envelopes may still
   contain plaintext. Never copy those rows to an issue, terminal transcript or trace.
2. Deploy compatible readers on every node before admitting new work. Older API
   versions cannot consume the protected JSON content type, the versioned email
   snapshot or protected direct-provider payloads. Keep a compatible release available
   for rollback. A failed decryption needs investigation, never an unprotected resend.
3. Share the same ASP.NET Core Data Protection application and durable key ring
   across API and worker instances. Identity uses Valkey. Restrict the key store,
   retain keys for the lifetime of recoverable work and test recovery before rotation.
   A PostgreSQL archive and the matching Valkey keys together expose the original content.
4. Use encrypted storage for the host, database, temporary areas, replicas and the
   backup directory. The launcher creates compressed archives. Require private access,
   encrypt archives before transfer using separately managed backup keys, and limit
   restore access. Apply a documented deletion schedule to local and off-host copies,
   WAL and snapshots. Log backup identifiers and verification results only.
5. Keep outbound access blocked during restore. Reapply revocations and reconcile
   external receipts before enabling any sender. Do not replay an uncertain attempt.
   An old snapshot can contain an unsent-looking copy of an accepted operation.

## Privacy checks

Run the fast tests for Notifications and shared infrastructure. The
[retention tests](../../api/tests/Modules/Notifications/Wallow.Notifications.Tests/Infrastructure/Delivery/ManagedEmailTests.Protection.cs)
use synthetic markers and controlled time. The
[serializer test](../../api/tests/Wallow.Shared.Infrastructure.Tests/Messaging/ProtectedMessageStorageTests.cs)
checks a legacy read, a protected round trip, wrong-type rejection and dead-letter diagnostics.
The disposable [managed transport](../test-apprise.sh) fixture with `--managed` checks
queued and completed records. The [application fixture](../test-notification-journey.sh)
checks the committed PostgreSQL inbox and a quarantined failure.
The [OTLP receiver tests](../../api/tests/Wallow.Api.Tests/TelemetryExportTests.cs)
check exported telemetry for private fields, including recipient, content,
credential and link markers. They also verify that the notification meter keeps
the channel, route and outcome labels.

For a deployment rehearsal, submit an approved synthetic marker through a private sink.
Check the marker reaches only the intended recipient. Look for the marker, test links,
destination and test credential in application and gateway logs, exported telemetry,
temporary files and a decrypted **isolated** backup. Inspect queue storage separately
from the original test business record. Count matches without printing values. Verify
the restored key ring can open an authorized test envelope and the quarantined copy
cannot send. Remove the fixture and its archives. A match in an unexpected location
blocks release. Security owns exposure review and credential replacement. Operations
owns egress isolation, revocation, archive deletion and recovery evidence.

The [two-build rehearsal](README.md#exercise-two-compatible-builds) streams
the disposable pre-send dump into GnuPG and restores it directly to a fresh
database. The random passphrase, key ring, source ledger and encrypted dump
share a restricted temporary workspace removed at exit. Run on a trusted
test host, inspect cleanup after interruptions and never use customer data.
Production requires separate custody of backup keys, verified access controls,
retention and destruction evidence.
