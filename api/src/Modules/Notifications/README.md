# Notifications Module

## Overview

The Notifications module handles multi-channel notification delivery (email, SMS, in-app, push) and user notification preferences. It is a consumer-only module: it listens to integration events from other modules through Wolverine local queues and dispatches notifications through the appropriate channels.

Each notification channel has its own domain entities, delivery pipeline, and status tracking with retry support. Users can configure per-channel and per-notification-type preferences to control what they receive.

## Architecture

Look under [Features](Wallow.Notifications/Features) for the
[vertical slice](../../../../docs/architecture/overview.md) that handles an HTTP operation
or delayed push delivery.
[EventHandlers](Wallow.Notifications/EventHandlers) owns recipient selection. Follow
[Channels](Wallow.Notifications/Channels) for delivery policies. Each of the eight Inquiries
subscriptions uses a separate durable local queue. In-app delivery deduplicates by event,
tenant, user and notification kind. External email delivery remains subject to provider retries.
The host preserves the previous Hangfire type name for queued email retries.

**Database Schema**: `notifications` (PostgreSQL)

Integration event handlers in `Wallow.Notifications/EventHandlers/` select
recipients and delegate delivery to channel services. Email and SMS check preferences
when the request includes both a user ID and a notification type. A public inquiry reply
uses the linked submitter’s ID and the `InquiryComment` setting in the inquiry tenant.
Muting email globally (`*`) or for that type prevents both storage and sending. Guests
receive email without an account lookup. Internal comments create no email or in-app
notification. In-app delivery saves before sending the realtime update to the specified
user in the resolved tenant. Push queues one `DeliverPushCommand` per eligible
device and schedules retries independently.

## Notification Channels

### Email

- **EmailMessage** (Aggregate Root): Tracks email delivery with subject, body, recipient, status, and retry count.
- **EmailPreference**: Per-user, per-notification-type opt-in/out for email delivery.
- **Value Objects**: `EmailAddress` (validated format), `EmailContent` (subject + body).
- **Status**: `Pending -> Sent | Failed` (failed messages can be retried up to 3 times).
- **Provider**: Configurable via `Notifications:Email:Provider` (defaults to SMTP). Uses Polly resilience pipeline.
- **Background Job**: The [API host](../../Wallow.Api/Program.cs) schedules `RetryFailedEmailsJob` every five minutes when Notifications is enabled.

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
| `EmailStatus` | Pending, Sent, Failed |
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

`DeliverPush` is queued by `SendPushHandler`. The message-only `ArchiveNotification`,
`GetChannelPreferences`, `GetEmailPreferences`, `SetChannelPreference` and
`UpdateEmailPreferences` handlers have no matching HTTP action. Preserve their identities for
existing senders and stored envelopes. Check the public catalog, handler compilation and
module integration tests before changing delivery or queue names.
