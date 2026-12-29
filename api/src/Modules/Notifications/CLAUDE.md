# Notifications module

- The Application layer is organized **by channel** (`Email`, `InApp`, `Push`, `Sms`), each with
  its own `Commands/`/`Queries/`/`DTOs/`; integration-event handlers go in the flat
  `EventHandlers/` directory at the Application root, not inside channels.
- Handler naming: `{Event}NotificationHandler` (email), `{Event}InAppHandler` (in-app),
  `{Event}SseHandler` (SSE).
- Check `INotificationPreferenceChecker` before sending.
- `RetryFailedEmailsJob` is registered scoped but invoked externally — not auto-scheduled here.
- Keep delivery logic in channel services. Do not dispatch another handler inline from an
  event handler or a helper. Preserve the explicit save before realtime delivery.
- Push queues a `DeliverPushCommand` per eligible device and schedules retries independently.
  `NotificationCreatedEvent` in `Shared.Contracts` has no publishers or consumers.
