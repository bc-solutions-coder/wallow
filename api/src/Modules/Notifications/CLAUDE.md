# Notifications module

- The Application layer is organized **by channel** (`Email`, `InApp`, `Push`, `Sms`), each with
  its own `Commands/`/`Queries/`/`DTOs/`; integration-event handlers go in the flat
  `EventHandlers/` directory at the Application root, not inside channels.
- Handler naming: `{Event}NotificationHandler` (email), `{Event}InAppHandler` (in-app),
  `{Event}SseHandler` (SSE).
- Email and SMS check `INotificationPreferenceChecker` when the request includes both a user and
  a notification type. Keep transactional messages without those fields independent of preferences.
- `RetryFailedEmailsJob` is registered scoped but invoked externally — not auto-scheduled here.
- Event handlers select recipients, render templates and call the scoped services in
  `Channels/{Email,Sms,InApp}/Delivery/`. Pass the cancellation token through. Each service
  validates its input before writing. Preserve the explicit save before realtime delivery.
- Push queues a `DeliverPushCommand` per eligible device and schedules retries independently.
  `NotificationCreatedEvent` in `Shared.Contracts` has no publishers or consumers.
