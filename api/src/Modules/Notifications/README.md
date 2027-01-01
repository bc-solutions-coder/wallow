# Notifications Module

## Overview

The Notifications module handles multi-channel notification delivery (email, SMS, in-app, push) and user notification preferences. It is a consumer-only module: it listens to integration events from other modules through Wolverine local queues and dispatches notifications through the appropriate channels.

Each channel tracks delivery separately. Only an eligible managed delivery or a confirmed retryable push failure can be retried automatically. Users can configure per-channel and per-notification-type preferences to control what they receive.

## Architecture

Look under [Features](Wallow.Notifications/Features) for the
[vertical slice](../../../../docs/architecture/overview.md) that handles an HTTP operation
or delayed push delivery.
[EventHandlers](Wallow.Notifications/EventHandlers) owns recipient selection. Follow
[Channels](Wallow.Notifications/Channels) for delivery policies. Each of the eight Inquiries
subscriptions uses a separate durable local queue. In-app delivery deduplicates by event,
tenant, user and notification kind. Consult the [flow decisions](../../../../scripts/notifications/flows.csv)
before changing a route. Each entry identifies the affected profile, owner, evidence and
next test. A local sink, a suppressed send or a retained adapter cannot establish live delivery.

**Database Schema**: `notifications` (PostgreSQL)

Integration event handlers in `Wallow.Notifications/EventHandlers/` select
recipients and delegate delivery to channel services. Legacy email and SMS check preferences
when the request includes both a user ID and a notification type. A public inquiry reply
uses the linked submitter’s ID and the `InquiryComment` setting in the inquiry tenant.
Muting email globally (`*`) or for that type suppresses delivery. The operation receipt remains. Guests
receive email without an account lookup. Internal comments create no email or in-app
notification. In-app delivery saves before sending the realtime update to the specified
user in the resolved tenant. Managed push freezes a per-device audience for each self-test.
The legacy path queues a separate `DeliverPushCommand` per eligible device.

## Notification Channels

### Email

- **EmailMessage** (Aggregate Root): Tracks email delivery with subject, body, recipient, status, and retry count.
- **EmailPreference**: Per-user, per-notification-type opt-in/out for email delivery.
- **Value Objects**: `EmailAddress` (validated format), `EmailContent` (subject + body).
- **Legacy status**: `Pending -> Sent | Failed` with one SMTP attempt. Terminal receipts discard the protected payload.
- **Provider**: Configurable via `Notifications:Email:Provider` (defaults to SMTP). Polly limits the time spent on the SMTP submission.
- The [API host](../../Wallow.Api/Program.cs) removes the old `retry-failed-emails` schedule on startup. Already queued jobs deserialize, warn and exit without reading or sending email. Keep old readers fenced. A failed SMTP call can still have reached the relay.

#### Managed email delivery

[Inquiry handlers](Wallow.Notifications/EventHandlers/) validate the tenant header
and committed facts with Inquiries. Each email, inbox or realtime receiver works
independently. A public reply goes to the original submitter. An internal comment
creates no submitter mail or inbox entry. Only authorized same-tenant readers get
the appropriate inquiry stream. Inbox previews require the recipient and
`notifications.read`. The inbox write precedes the preview.

All four switches under `Notifications:ManagedEmail` default to false.
Configure routes and keys before enabling any producer. Restart all replicas
together when changing which implementation owns new requests.

| Switch | Effect |
|---|---|
| `EnqueueEnabled` | Admit new inquiry operations and managed Identity operations. A disabled inquiry receiver needs an explicit replay. |
| `DispatchEnabled` | Scan committed work every five seconds and permit immediate shared submissions. Pause this first to preserve queued work. A pause cannot cancel an in-flight POST. |
| `IdentityEnabled` | Mark new Identity receipts for Apprise and permit their admission and dispatch. Keep enqueue and dispatch on while issuing managed credentials. |
| `SharedEnabled` | Select the immediate Apprise implementation of `IEmailService` at startup. Explicit direct email remains bound to SMTP where available. |

For production use the [private gateway](../../../../scripts/gateway/README.md)
and the [operations and recovery procedure](../../../../scripts/notifications/README.md).
The launcher mounts a validated file and binds it to one approved TLS origin.
Select `disabled`, `direct`, `mixed` or `managed` explicitly. All modes disable automatic SMTP retries.
Review uncertain submissions against provider receipts before any manual action.
A global pause stops dispatch and still allows managed admission and expiry.

The legacy provider setting `Notifications:Email:Provider` only selects SMTP.
An unrecognized value fails startup. Configure Apprise through the switches above. A managed operation cannot switch to SMTP on failure.
Before disabling Identity routing, drain its queue or pause dispatch. Disabling
Identity alone pauses platform work and can block pending tenant mail.

| Purpose | Sender profile | Policy and destination |
|---|---|---|
| `InquirySubmitted` | `inquiries` | Required, configured admin mailbox matching the committed fingerprint |
| `InquiryCommentAdded` | `inquiries` | Guest or Preference with type `InquiryComment` |
| `InquiryStatusChanged` | `inquiries` | Guest or Preference with type `InquiryStatusChanged` |
| `OrganizationCreated`, `OrganizationMemberAdded` | `identity` | Preference with the exact purpose as type |
| `OrganizationMemberRemoved`, `UserRoleChanged`, `AccessRequested`, `InvitationCreated`, `OrganizationSuspendedByPlatform`, `ClientSuspendedByPlatform`, `OrganizationDeleted` | `identity` | Required, frozen tenant audience |
| `EmailVerificationRequested`, `EmailVerified`, `PasswordResetRequested`, `PasswordChanged`, `MagicLinkRequested`, `OtpCodeRequested` | `identity` | Required, one platform mailbox through `PlatformRoutes` |
| `SharedEmail` | `default` or an enrolled From mailbox | Required, one tenant recipient per call |

Configure both Guest and Preference routes for replies and status changes.
A later account link can veto queued guest mail without redirecting it.
Required notices have no preference type. Put platform routes in the separate
collection without a tenant ID. Only the six named Identity operations qualify.
An absent tenant on a tenant operation is an error.

Each entry in `Routes` must uniquely match `TenantId`, `Purpose`, `SenderProfile`, `Policy`
and `NotificationType`. Use `Guest` only for recipients without a linked user, with no
preference type. Use `Preference` with a nonempty user ID and an explicit type for members.
Both wildcard and type-specific opt-outs apply at enqueue and dispatch. The platform
tenant is excluded. A purpose identifies the event independently of preference type.

Configure `Enabled`, `Revision`, HTTPS `Origin` without a trailing slash, `ConfigurationKey`,
`Tag`, `Username` and a secret-backed `Password` for a locked Apprise login. Provision
exactly one saved SMTP service for that tag, with a fixed sender, only the `recipient`
template field, no default recipients, no copies and `retry=0`. Publish changes to that
service under a new immutable revision and key. Changing the route blocks queued work
until reconciled. The isolated Testing environment also permits `http://apprise:8000`.

The operation key is tenant, source ID and purpose in the email channel. Preserve
`email_operations` even when erasing messages. Retries and replays never expand the
original recipient set. Events older than 30 days or more than five minutes in the
future require reconciliation. The migration refuses a downgrade with existing
receipts. Pause both switches and retain the schema when rolling back application code.

Managed tenant mail protects the exact mailbox, policy, subject and HTML together
using ASP.NET Core Data Protection. New tenant work expires within 24 hours of
the original event or earlier if the issuer requires it. Identity rows carry
references. The worker reads the protected issuance record immediately before
sending. A terminal outcome discards the destination and content. Legacy SMTP
receipts have a separate protected payload and no automatic replay.

Share and retain the Data Protection key ring across worker instances and restarts.
Review the [privacy and retention procedure](../../../../scripts/notifications/privacy.md)
before upgrading. It covers older plaintext work, expiry while paused, encrypted
Wolverine bodies, private temporary storage and backup handling.

The worker commits a one-minute claim, then a versioned attempt before network I/O.
`Accepted` records gateway acceptance only. A lost acknowledgement or expired active
attempt becomes `Unknown`. Check independent sink or provider records before intervening.
`Blocked` requires fixing authorization or configuration. `Suppressed` and `Failed` are
terminal. Enable `RejectsBeforeSendOn429` only when the trusted gateway guarantees a
429 rejects the request before forwarding. Only that case can retry, after at least
30 and 120 seconds respectively, with at most three total attempts. A longer Retry-After
is honored up to one hour. Stop if the delay exceeds that limit or reaches expiry.

#### Identity and shared email rollout

Apply the Inquiries `CaptureInquiryNotices`, Notifications `PlatformIdentityMail`
and Identity `DigestInvitationTokens` migrations after their predecessors. Back up
the databases first. Keep the digest migration on rollback. Drain old credential
events and review legacy plaintext retry records before deploying the new
contracts. Retire outstanding credentials that lack a valid issuance record
and reissue as needed. Allow 60 seconds for previously issued sign-in tickets
to drain. New tickets require the original user ID and security stamp at
exchange. A changed or locked account must sign in again. Keep the Data Protection key ring shared and durable.
Identity depends on a trusted, persistent Valkey instance with single-node
atomic multi-key operations. Only store secrets in protected configuration.

The Identity issuer snapshots the operation and audience. Notifications treats
the event as a wake-up, validates the issuance record, and saves the entire
deduplicated batch including empty results. Each mailbox has an independent
outcome. Platform due work lives in `notifications.platform_email_messages`
and shares the tenant delivery state machine. A send checks current validity
without redeeming credentials. Replacement or revocation after the final check
can race a POST. Redemption must still succeed at Identity. Never log callback
URLs, credentials, raw messages, addresses or Apprise title headers.

Identity business writes, receipt creation and event publication are separate.
A crash before durable publication can lose a notice. Reconcile by operation
ID and reissue credentials or invitations through Identity. For administrative
notices, confirm the business change and the original recipient set before
intervening. Direct SMTP makes a single submission attempt. Reconcile an uncertain outcome before reissuing.

Shared methods complete on confirmed Apprise acceptance. They throw on rejection
or uncertainty. Reconcile an ambiguous result before another submission. A
request has one POST and no durable retry. Uploads use `template[recipient]`,
`attach` and a UTF-8 `X-Apprise-Title` header. The client clears its temporary
byte copy on completion. Allow 10 MiB of file content plus form overhead at
ingress, set `APPRISE_ATTACH_SIZE=10` and `APPRISE_UPLOAD_MAX_MEMORY_SIZE=11`
on the dedicated upload route and disable request/header logging. Multipart
HTML is limited to 32,768 characters. Supply the exact MIME type. The generic
binary type is safe only for extensionless, `.bin` and `.dat` names.

See the [isolated test procedure](../../../../docs/development/testing.md#apprise-email-smoke-test).

### SMS

Welcome SMS stays **off by default**. Neither [user management](../Identity/Wallow.Identity/Services/UserManagementService.cs)
nor [external registration](../Identity/Wallow.Identity/Features/Account/CompleteExternalRegistration/AccountController.CompleteExternalRegistration.cs)
supplies a verified phone. The built-in deployment has no [verification source](Wallow.Notifications/Channels/Sms/Delivery/IWelcomeSmsQueue.cs).
Changing a flag or adding a phone to an event cannot enable delivery. Login codes remain on their existing path.

[UserRegisteredNotificationHandler](Wallow.Notifications/EventHandlers/UserRegisteredNotificationHandler.cs)
forwards the event and independent tenant header to the managed queue. Tenant, header and
restored scope must agree. Platform registrations are ineligible. For each valid tenant
registration, the original receipt wins even when disabled, missing a phone or opted out.
Replaying an event cannot expand the audience. The queue rejects events older than 30 days
or more than five minutes ahead. A welcome expires 24 hours after the original registration.

An approved source must attest to the registration ID, occurrence time, tenant, account,
verified number and affirmative consent. Rotate its generation if any grant changes.
Notifications also requires a matching opted-in `SmsPreference` and honors both `*` and
`Welcome` channel vetoes. The worker rechecks these after verification before submission.
An opt-out arriving after that check may race an in-flight request. Collecting phones and
managing proof of ownership remain outside this module.

#### Route and cost controls

- Apply `20261231225559_ManagedWelcomeSms` before deploying the consumer. Preserve
  `notifications.welcome_sms` and `notifications.sms_budgets` on rollback. The downgrade
  refuses to drop a populated table. Pending payloads use the shared Data Protection key
  ring. Terminal receipts discard the payload. Retain receipts across the replay window.
- `Notifications:ManagedSms:EnqueueEnabled` controls new eligibility. When false, the
  queue records suppression for valid tenant events. `DispatchEnabled` pauses queued
  work independently. Both default to false. An enabled route also needs an approved
  verifier and the release checks below.
- Configure exactly one entry per tenant under `Notifications:ManagedSms:Routes`.
  Set `TenantId`, `Enabled`, `Revision`, HTTPS `Origin`, `ConfigurationKey`, `Username`,
  a secret `Password`, `Tag` equal to `sms`, the enrolled `From` number and positive
  `MaxSegments` and `DailySegmentLimit`. Pin one locked gateway profile and one Twilio
  service with `retry=0`, `overflow=upstream` and the single `phone` template field.
  Keep credentials and the actual sender selection in Apprise. Match `From` to that
  sender and rotate the revision whenever its remote settings change. Prevent gateway
  profile edits by the sending principal. Never use the synthetic fixture in production.
- The [adapter](Wallow.Notifications/Delivery/AppriseSmsAdapter.cs) requires one
  canonical number with a leading plus and 10–14 ASCII digits. The sender needs 11–14.
  An equal destination, lists, formatting, leading zero or unsupported length fail
  locally. The adapter sends plain text with no title and a maximum of 1,600 UTF-16
  units. It rejects invalid text and surrounding whitespace. Welcome text includes
  the configured app name and omits user-supplied names.
- [Segment estimates](Wallow.Notifications/Domain/Channels/Sms/ValueObjects/SmsContent.cs)
  count GSM-7 extensions and UTF-16 pairs. Single-part capacities are 160 and 70.
  Multipart estimates use conservative capacities of 152 and 66 to cover toll-free
  routes. The tenant's UTC daily limit reserves segments in the same transaction as
  each dispatch attempt. Pauses before sending and proven rejections release the
  reservation. Accepted and uncertain sends retain it. Carrier billing, country
  restrictions, surcharges and final delivery require independent provider evidence.
- `Accepted` means Apprise acknowledged the submission. No Twilio SID is available
  through this route. `RequireProviderReceipt=true` blocks the route. Reconcile
  `Unknown` with provider evidence before any manual follow-up. An ambiguous 424,
  timeout, or interrupted dispatch has no automatic retry. Only set
  `RejectsBeforeSendOn429` for a verified ingress rejection before forwarding.
  Then the worker honors Retry-After within expiry and the three-attempt cap.

Before live use, obtain an approved consent source, reconcile old phone-bearing envelopes
and dead letters, secure the preference store, verify
gateway drift controls and provider opt-outs, and run a sandbox and authorized
handset check. See the [isolated test](../../../../docs/development/testing.md#apprise-sms-test).

Legacy `SmsMessage` and direct `TwilioSettings` remain available separately.
The development `NullSmsProvider` records a failed direct result with reason
`provider-suppressed` and logs no address or content. Direct SMS keeps a redacted receipt. Registration never calls
either legacy provider or falls back on a managed failure.

### In-App

- **Notification** (Aggregate Root): Persistent in-app notification with title, message, type, read/archive state, optional action URL, and source module tracking.
- **Real-time Delivery**: SSE (Server-Sent Events) via `ISseDispatcher` for instant user and tenant-wide broadcasts.

### Push

#### Managed push rollout

Only the authenticated self-test enters the [managed queue](Wallow.Notifications/Delivery/ManagedPushQueue.cs).
A new HTTP call requests a new test. Replaying the same internal operation ID preserves the
first audience and result. `Alert` is the default type. Allow additional self-test types
explicitly in `Notifications:ManagedPush:AdditionalSelfTestTypes`. Treat values as case-sensitive.
Keep test content non-sensitive. Product events need separate authorization and acceptance tests.

1. Stop registrations and configuration writes across all old API instances. Drain legacy `DeliverPushCommand` jobs before upgrading. Resume writes only after all old producers and workers have stopped, including during rollback. Old envelopes without a
   generation are skipped. Apply the [push migration](Wallow.Notifications/Migrations/20261231234601_ManagedPushDelivery.cs)
   and share the ASP.NET Data Protection key ring across all API and worker instances.
   Reconcile duplicate case variants of Apple tokens per organization before upgrading.
   Confirm ownership or remove the associations and require fresh registration.
   An Apple refresh keeps the registration ID and changes its generation and timestamp.
2. For each native tenant and platform, follow the [operator procedure](../../../../scripts/provision_apprise_push.md).
   Verify the private gateway and replica mounts first. Allow only the selected
   project or bundle and Apple environment. Use an immutable revision and the corresponding
   tenant admin PUT. A tenant supplies a reference such as `apprise:mobile:v1`. Keep
   operator credentials, URLs and service accounts outside the API request. The existing
   admin GET shows one redacted configuration. Track active revisions per platform in the
   deployment inventory. A disabled configuration stays disabled on replacement.
3. For browsers, keep direct Web Push and follow the [browser guide](../../../../docs/development/browser-push.md).
   Store signing keys encrypted and retain old signers while subscriptions migrate.
   Retirement removes private material and preserves the public identity to prevent reuse.
   Disable Web Push to stop delivery. Deleting its key history is prohibited.
4. Both `Notifications:ManagedPush:EnqueueEnabled` and `DispatchEnabled` default to
   false. Use isolated test credentials first. Coordinate all producers when switching
   the self-test to managed enqueue. This changes the path for **all platforms**.
   Provide verified profiles for each intended native route. Missing routes are blocked.
   Managed sends never use the log provider or fall through to legacy credentials.
   Keep dispatch off until ready to process the frozen audiences. Enable each live route
   only after confirming the real-device and revocation checks in the
   [redesign plan](../../../../docs/plans/2026-12-31/1559-apprise-notification-migration.md#phase-6--implement-push-by-platform).
5. Pause dispatch across workers to investigate. Disable the tenant platform, remove or
   replace native references and revoke old credentials on **every** replica. Check
   revoked access and retire upstream credentials. An in-flight request can still complete.
   Re-enabling cannot revive queued work for the previous tenant configuration. To roll
   back, stop producers and dispatchers together, reconcile pending work and restore the
   previous verified route explicitly. Keep the schema. Downgrade refuses to drop receipts
   or profile references. Disabling managed enqueue alone selects the legacy producer.

The [worker](Wallow.Notifications/Delivery/PushDispatchWorker.cs) keeps one result per
registration. It checks active organization, membership, user and lockout through Identity, both
preference vetoes, generation, owner, platform, expiry and current route before sending.
When Identity is unavailable the worker cannot authorize a send. A protected payload remains
while work is pending and is cleared at completion. A mixed result is `Partial`. Inspect
`notifications.push_deliveries` by tenant and source ID for the individual reasons.
`Accepted` records a transport acknowledgement. `Unknown` requires reconciliation.
A generic Apprise 424, an interrupted attempt or a lost reply never authorizes replay or
device removal. Direct Web Push 404/410 can deactivate the matching generation.
Confirmed transient failures allow at most three attempts within 24 hours. The worker
honors a longer Retry-After within that deadline. Direct browser requests retain an
86,400-second TTL and a 3,993-byte serialized payload limit.

#### Legacy push and direct Apple credentials

The original `PushMessage` and `DeliverPushCommand` path remains available when managed
enqueue is off and direct delivery is allowed. Empty audiences leave no pending message.
The log-only provider records a failed result with reason `provider-suppressed`.
Several device commands can update a single legacy message. Its last result cannot prove
the disposition of every device. Reconcile each attempt before cutover.

Direct APNs uses an encrypted JSON credential with `teamId`, `keyId`,
`bundleId`, `environment` (`sandbox` or `production`) and a `privateKey` containing
a P-256 PKCS#8 PEM. Replace old static bearer credentials before sending. Verify the
bundle, key and real handset in that environment. A generic rejection cannot deactivate
a registration. Legacy FCM remains unverified. The legacy log fallback never proves
delivery. Managed native profiles carry title and body. Browser clicks also carry the
validated local path.

## User Preferences

- **ChannelPreference**: Per-user, per-channel, per-notification-type granular enable/disable control.
- **NotificationPreferenceChecker**: Checks preferences before dispatching to determine if a user should receive a notification on a given channel.

## Enums

| Enum | Values |
|------|--------|
| `NotificationType` | TaskAssigned, TaskCompleted, TaskComment, SystemAlert, Mention, SystemNotification, InquirySubmitted, InquiryComment |
| `ChannelType` | Email, Sms, InApp, Push |
| `EmailStatus` | Pending, Sent, Failed, Claimed, Dispatching, Accepted, Suppressed, Blocked, Unknown |
| `DeliveryStatus` | Shared dispatch states for managed SMS and email. Only legacy mail uses `Sent`. |
| `SmsStatus` | Pending, Sent, Failed |
| `PushStatus` | Pending, Delivered, Failed |
| `PushPlatform` | Fcm, Apns, WebPush |

## Integration Events Consumed

This module handles events from other modules via Wolverine. All event types are defined in `Wallow.Shared.Contracts`.

| Source Module | Events |
|---------------|--------|
| Identity | `EmailVerificationRequestedEvent`, `EmailVerifiedEvent`, `UserRegisteredEvent`, `PasswordChangedEvent`, `PasswordResetRequestedEvent`, `UserRoleChangedEvent`, `OrganizationCreatedEvent`, `OrganizationMemberAddedEvent`, `OrganizationMemberRemovedEvent`, `InvitationCreatedEvent`, `MagicLinkRequestedEvent`, `OtpCodeRequestedEvent`, `AccessRequestedEvent`, `ClientSuspendedByPlatformEvent`, `OrganizationSuspendedByPlatformEvent`, `OrganizationDeletedEvent` |
| Inquiries | `InquirySubmittedEvent`, `InquiryCommentAddedEvent`, `InquiryStatusChangedEvent` |

## API Endpoints

All endpoints require authentication.

### In-App Notifications (`/v1/notifications`)

| Method | Endpoint | Description |
|--------|----------|-------------|
| `GET` | `/v1/notifications` | Get paginated notification history |
| `GET` | `/v1/notifications/unread-count` | Get unread count |
| `POST` | `/v1/notifications/{id}/read` | Mark notification as read |
| `POST` | `/v1/notifications/read-all` | Mark all as read |

### Notification Settings (`/v1/notification-settings`)

| Method | Endpoint | Description |
|--------|----------|-------------|
| `GET` | `/v1/notification-settings` | Get user notification settings |
| `PUT` | `/v1/notification-settings/channel` | Enable/disable a channel |
| `PUT` | `/v1/notification-settings/type` | Enable/disable a notification type per channel |

### Push Devices (`/v1/push`)

| Method | Endpoint | Description |
|--------|----------|-------------|
| `POST` | `/v1/push/devices` | Register a device |
| `DELETE` | `/v1/push/devices/{id}` | Deregister a device |
| `GET` | `/v1/push/devices` | Get user's registered devices |
| `POST` | `/v1/push/send` | Request a push self-test for the signed-in user |

These routes require an authenticated user and organization context. Developer applications
can use them for the signed-in member without notification administration permissions.
Device listing and removal are limited to that user in the current organization. Removing
another user's device, or a device in another organization, returns `404`.

Registration takes `{ "platform": 0, "token": "installation:registration" }`
with the device's actual SDK token. Managed FCM (0) requires two nonempty
parts separated by one colon, at most 1024 characters total. Both parts allow
ASCII letters, digits, underscores and dashes. Direct FCM also accepts legacy
single-part tokens and allows up to 2048 characters. APNs (1) requires
exactly 64 hex digits. Web Push (2) requires the subscription and signer ID
instead of a token. Repeating the same registration for the same
owner succeeds with one active device, including concurrent retries and reactivation after
removal. Malformed or wrong-platform native tokens fail validation first. A valid
token with a conflicting active owner or platform returns `409` with code `DeviceRegistration.Conflict`. The owner must remove the existing
registration before another user can register it. The previous owner cannot remove or
reclaim the new owner's registration. Token uniqueness is organization-scoped.

`POST /v1/push/send` takes `{ "title": "Test", "body": "Hello", "notificationType": "Alert" }`.
The server always uses the signed-in user as recipient. There is no recipient selector;
regenerate SDK clients that used the former `recipientId` field. Push preferences still
apply. A `204` response means processing was accepted; it does not confirm browser receipt.
A managed test with only unavailable Web Push signers returns `409`. Empty and muted audiences return `204`.

Follow the [physical device checklist](../../../../scripts/notifications/acceptance.md#mobile-trials-63-and-64)
before approving any native route. Direct APNs requires an echoed `apns-id`
and HTTP 200 for acceptance. Recognized transient reasons respect `Retry-After`.
Only a correlated 410 Unregistered timestamp at or after the registration
and no later than the current time can retire it. Direct Firebase checks for
an HTTP 200 with a v1 message resource name. Independently verify the actual
project. Neither provider acknowledgement proves device receipt.
An ambiguous direct attempt retains `delivery-unknown` even if another
device succeeds in a later update. Concurrent legacy writes can still replace
the aggregate outcome. Reconcile individual attempts before retry or cutover.

### Push Configuration - Admin (`/v1/admin/push/config`)

| Method | Endpoint | Description |
|--------|----------|-------------|
| `GET` | `/v1/admin/push/config` | Get tenant push config |
| `PUT` | `/v1/admin/push/config` | Upsert tenant push config |
| `PATCH` | `/v1/admin/push/config/enabled` | Enable/disable push for a platform |
| `DELETE` | `/v1/admin/push/config/{platform}` | Remove tenant push config |

## Configuration

| Section | Purpose |
|---------|---------|
| `ConnectionStrings:DefaultConnection` | Shared PostgreSQL connection |
| `Smtp` | SMTP email provider settings |
| `Notifications:Email:Provider` | Email provider selection (default: `Smtp`) |
| `Notifications:ManagedSms` | Welcome policy, worker control and per-tenant Apprise routes |
| `Notifications:ManagedEmail` | Tenant and platform routes, immediate shared delivery and retiring senders |
| `Notifications:ManagedPush` | Managed dispatch, native profiles and delivery controls |
| `TwilioSettings` | Direct Twilio credentials where allowed. Missing credentials suppress delivery. |

Remove stale `Smtp:MaxRetries` and `PushSettings` entries from local overrides. Configure
direct push credentials per tenant. A managed gateway login never replaces the browser
subscription, VAPID signer or Wallow's permission checks. For key rotation, recovery
and evidence review, use the [support procedure](../../../../scripts/notifications/README.md#account-for-existing-work).

## Dependencies

| Project | Purpose |
|---------|---------|
| `Wallow.Shared.Kernel` | Base entities, value objects, multi-tenancy, Result pattern, identity types |
| `Wallow.Shared.Contracts` | Integration event definitions from other modules |
| `Wallow.Shared.Infrastructure.Core` | Cross-cutting infrastructure — tenant-aware persistence, caching, messaging ([README](../../Shared/Wallow.Shared.Infrastructure.Core/README.md)) |

## Testing

```bash
./scripts/run-tests.sh notifications
```

## EF Core Migrations

```bash
dotnet ef migrations add MigrationName \
    --project api/src/Modules/Notifications/Wallow.Notifications \
    --startup-project api/src/Wallow.Api \
    --context NotificationsDbContext
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)

## Follow a preference or push change

The HTTP action owns binding and authorization. Follow its actual call with
`scripts/wallow-navigate.py http UserNotificationSettingsSetNotificationTypeEnabled`. The type toggle
uses the channel-enabled command. The push configuration actions call the key service
directly. [WebPushCredentials](Wallow.Notifications/Services/WebPushCredentials.cs) decides
which credentials can serve a registration and when an old key can retire.
[WebPushConfiguration](Wallow.Notifications/Services/WebPushConfiguration.cs) owns configuration,
key generation and persistence. Keep provider calls and private material there.

Only legacy `DeliverPush` is queued by `SendPushHandler`. The message-only `ArchiveNotification`,
`GetChannelPreferences`, `GetEmailPreferences`, `SetChannelPreference` and
`UpdateEmailPreferences` handlers have no matching HTTP action. Preserve their identities for
existing senders and stored envelopes. Check the public catalog, handler compilation and
module integration tests before changing delivery or queue names.
