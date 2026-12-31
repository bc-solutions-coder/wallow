# Notifications Module

## Overview

The Notifications module handles multi-channel notification delivery (email, SMS, in-app, push) and user notification preferences. It is a consumer-only module: it listens to integration events from other modules via Wolverine in-memory messaging and dispatches notifications through the appropriate channels.

Each notification channel has its own domain entities, delivery pipeline, and status tracking with retry support. Users can configure per-channel and per-notification-type preferences to control what they receive.

## Architecture

```
src/Modules/Notifications/
+-- Wallow.Notifications.Domain         # Entities, Value Objects, Enums, Domain Events
+-- Wallow.Notifications.Application    # Commands, Queries, Handlers, Event Handlers, DTOs
+-- Wallow.Notifications.Infrastructure # EF Core, Repositories, Provider Integrations, Jobs
+-- Wallow.Notifications.Api            # Controllers, Request/Response Contracts
```

**Database Schema**: `notifications` (PostgreSQL)

Integration event handlers in `Wallow.Notifications.Application/EventHandlers/` select
recipients and delegate delivery to channel services. Email and SMS check preferences
when the request includes both a user ID and a notification type. In-app delivery saves
before sending the realtime update. Push queues one `DeliverPushCommand` per eligible
device and schedules retries independently.

## Notification Channels

### Email

- **EmailMessage** (Aggregate Root): Tracks email delivery with subject, body, recipient, status, and retry count.
- **EmailPreference**: Per-user, per-notification-type opt-in/out for email delivery.
- **Value Objects**: `EmailAddress` (validated format), `EmailContent` (subject + body).
- **Status**: `Pending -> Sent | Failed` (failed messages can be retried up to 3 times).
- **Provider**: Configurable via `Notifications:Email:Provider` (defaults to SMTP). Uses Polly resilience pipeline.
- **Background Job**: The [API host](../../Wallow.Api/Program.cs) schedules `RetryFailedEmailsJob` every five minutes when Notifications is enabled.

#### Managed email delivery

Inquiry status changes use the managed queue. Other email flows still use
`IEmailDeliveryService.SendAsync` and their existing provider. The
[status event handlers](Wallow.Notifications.Application/EventHandlers/) validate
the producer's tenant header and transition against Inquiries before enqueueing
or publishing an SSE frame. The `InquiriesRead` permission grants access to the
same-tenant update. An email outage leaves this stream independent.

For each participating tenant, configure both routes with purpose `InquiryStatusChanged`
and sender profile `inquiries`. The `Guest` route has no notification type. The
`Preference` route requires type `InquiryStatusChanged`. Both send only to the exact
submitted address. A later account link can veto a pending guest message through
the account's wildcard or status-specific email preference. It cannot redirect mail.
Run [the HTTP journey](../../../../scripts/test-notification-journey.sh) with Docker and
the repository SDK to verify delivery against a private Mailpit.

Both switches under `Notifications:ManagedEmail` default to false. `EnqueueEnabled`
controls new submissions. `DispatchEnabled` lets the worker scan committed rows every
five seconds. A pause leaves queued rows in place. It cannot cancel an in-flight POST.
Never fall back to direct SMTP for an operation already submitted to the queue.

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

Managed messages store the exact mailbox and policy context using ASP.NET Core Data
Protection. Share and retain the key ring across worker instances and restarts.
Subject and HTML remain in the existing message columns. Apply content retention
policies to those columns. The legacy retry job excludes all managed messages.

The worker commits a one-minute claim, then a versioned attempt before network I/O.
`Accepted` records gateway acceptance only. A lost acknowledgement or expired active
attempt becomes `Unknown`. Check independent sink or provider records before intervening.
`Blocked` requires fixing authorization or configuration. `Suppressed` and `Failed` are
terminal. Enable `RejectsBeforeSendOn429` only when the trusted gateway guarantees a
429 rejects the request before forwarding. Only that case can retry, after at least
30 and 120 seconds respectively, with at most three total attempts. A longer Retry-After
is honored up to one hour. Stop if the delay exceeds that limit or reaches expiry.

See the [isolated test procedure](../../../../docs/development/testing.md#apprise-email-smoke-test).

### SMS

- **SmsMessage** (Aggregate Root): Tracks SMS delivery with phone number, body (max 1600 chars), status, and retry count.
- **Value Object**: `PhoneNumber` (E.164 format validation).
- **Status**: `Pending -> Sent | Failed`.
- **Provider**: Twilio (configured via `TwilioSettings`), falls back to `NullSmsProvider` when unconfigured.

### In-App

- **Notification** (Aggregate Root): Persistent in-app notification with title, message, type, read/archive state, optional action URL, and source module tracking.
- **Real-time Delivery**: SSE (Server-Sent Events) via `ISseDispatcher` for instant user and tenant-wide broadcasts.

### Push

- **PushMessage** (Aggregate Root): Tracks push notification delivery with status and retry support.
- **DeviceRegistration** (Entity): Maps a user's device token to a platform (FCM, APNS, WebPush).
- **TenantPushConfiguration** (Aggregate Root): Per-tenant push credentials with encryption, per-platform enable/disable.
- **Providers**: `FcmPushProvider`, `ApnsPushProvider`, `WebPushPushProvider`, `LogPushProvider` (fallback). Selected via `PushProviderFactory`.

## User Preferences

- **ChannelPreference**: Per-user, per-channel, per-notification-type granular enable/disable control.
- **NotificationPreferenceChecker**: Checks preferences before dispatching to determine if a user should receive a notification on a given channel.

## Enums

| Enum | Values |
|------|--------|
| `NotificationType` | TaskAssigned, TaskCompleted, TaskComment, SystemAlert, Mention, SystemNotification, InquirySubmitted, InquiryComment |
| `ChannelType` | Email, Sms, InApp, Push |
| `EmailStatus` | Pending, Sent, Failed, Claimed, Dispatching, Accepted, Suppressed, Blocked, Unknown |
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

Registration takes `{ "platform": 0, "token": "provider-token" }`, where platform is `0`
for FCM, `1` for APNs, and `2` for Web Push. Repeating the same registration for the same
owner succeeds with one active device, including concurrent retries and reactivation after
removal. An active token owned by another user, or registered with a different platform,
returns `409` with code `DeviceRegistration.Conflict`. The owner must remove the existing
registration before another user can register it. The previous owner cannot remove or
reclaim the new owner's registration. Token uniqueness is organization-scoped.

`POST /v1/push/send` takes `{ "title": "Test", "body": "Hello", "notificationType": "Alert" }`.
The server always uses the signed-in user as recipient. There is no recipient selector;
regenerate SDK clients that used the former `recipientId` field. Push preferences still
apply. A `204` response means processing was accepted; it does not confirm browser receipt.
Internal application-triggered notifications can still specify their intended recipient.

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
| `TwilioSettings` | Twilio SMS credentials (optional; `NullSmsProvider` used when absent) |
| `PushSettings` | Push notification settings |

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
    --project api/src/Modules/Notifications/Wallow.Notifications.Infrastructure \
    --startup-project api/src/Wallow.Api \
    --context NotificationsDbContext
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)
