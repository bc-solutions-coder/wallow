# Wallow Developer Onboarding

Follow the [developer guide](developer-guide.md#getting-started) to start Wallow.
Finish the [sign-in check](developer-guide.md#local-services) before tracing a request.
If you're creating a product from Wallow, see the [fork guide](fork-guide.md).

## Follow a request

Trace the notification history API from the repository root. These
[offline lookups](https://github.com/bc-solutions-coder/wallow/blob/main/.agents/skills/wallow-navigate/SKILL.md)
need Python 3.10+ and Git. They work even if a screen doesn't call the endpoint.

```bash
scripts/wallow-navigate.py http 'GET /v1/notifications'
scripts/wallow-navigate.py message GetUserNotificationsQuery
```

The first lookup connects the SDK operation to the controller. The second locates
the query handler and its tests. Together the action, query and handler form
the [vertical slice](../architecture/overview.md) for listing notifications.

1. **Web and Auth.** Auth handles sign-in. Web's [backend for frontend](../integrations/bff-pattern.md)
   keeps the tokens on the server and forwards API requests. See
   [frontend setup](../development/frontend-setup.md) for the app layout.
2. **API host.** In [Program.cs](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Program.cs),
   find the authentication, tenant resolution and authorization middleware.
   [WallowModules.cs](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/WallowModules.cs)
   connects the enabled modules to the host.
3. **Controller.** In [NotificationsController](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Features/GetUserNotifications/NotificationsController.GetUserNotifications.cs),
   find `GET /v1/notifications`. Notice where `GetNotifications` gets the user ID
   and how it passes the page number and size into `GetUserNotificationsQuery`.
4. **Handler.** [GetUserNotificationsHandler](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Features/GetUserNotifications/GetUserNotificationsHandler.cs)
   asks the repository for that user's page, maps the results and returns the total
   count. Follow the repository implementation to see the database query.

## Compare an event

Run `scripts/wallow-navigate.py message InquirySubmittedEvent` to locate the
publisher and consumers. Open
[InquirySubmittedNotificationHandler](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquirySubmittedNotificationHandler.cs).
Inquiries publishes a shared event. Notifications turns its fields into an email
and calls its delivery service. Each module owns its persistence. See
[messaging](../architecture/messaging.md) for cross-module contracts.

To see the event in a running app, [trace your first inquiry](observability.md)
using local Grafana or your existing collector.

## Make a first change

Read the [query tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Modules/Notifications/Wallow.Notifications.Tests/Features/GetUserNotifications/GetUserNotificationsHandlerTests.cs)
and [event tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Modules/Notifications/Wallow.Notifications.Tests/EventHandlers/InquirySubmittedNotificationHandlerTests.cs).
Try adding a test for an edge case and run the module's fast suite from the root.

```bash
dotnet restore api/Wallow.slnx
./scripts/run-tests.sh notifications
```

Use [testing](../development/testing.md) to choose additional checks and
[contributing](https://github.com/bc-solutions-coder/wallow/blob/main/CONTRIBUTING.md)
for the review and push workflow. For larger changes, follow the guides for
[API development](../development/api-development.md), [module creation](../architecture/module-creation.md)
and [database migrations](../development/database-migrations.md).
