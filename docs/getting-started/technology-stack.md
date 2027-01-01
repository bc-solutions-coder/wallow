# Technology stack

Start with the task you want to change. The links in the middle column lead to
maintainers’ documentation. The last column explains how Wallow uses the same tools.

| Task | Technology | How Wallow uses it |
| --- | --- | --- |
| Sign users in | [ASP.NET Core Identity](https://learn.microsoft.com/aspnet/core/security/authentication/identity), [OpenIddict](https://documentation.openiddict.com/), [openid-client](https://github.com/panva/openid-client) | The Identity module manages accounts and [API keys](../architecture/authentication.md#api-keys). OpenIddict issues tokens in the API. The [SDK’s server routes](../integrations/bff-pattern.md) handle the authorization code exchange for web apps. |
| Handle a request or event | [Wolverine](https://wolverinefx.net/), [FluentValidation](https://docs.fluentvalidation.net/) | Wolverine uses [local queues and PostgreSQL message storage](../architecture/messaging.md). After email verification, Notifications sends a welcome email and Inquiries links earlier submissions. |
| Schedule recurring work | [Hangfire](https://docs.hangfire.io/) | [Background jobs](../architecture/background-jobs.md) prune expired tokens and clean up orphaned storage objects. |
| Store business data | [EF Core](https://learn.microsoft.com/ef/core/), [Npgsql](https://www.npgsql.org/efcore/), [PostgreSQL](https://www.postgresql.org/docs/) | Each module owns its [database context and schema](../development/database-development.md). |
| Cache data and deliver live updates | [Valkey](https://valkey.io/docs/), [SignalR](https://learn.microsoft.com/aspnet/core/signalr/introduction) | Valkey supports [shared caching](../architecture/caching.md), sessions and [realtime delivery](../architecture/realtime.md). Server-sent events carry notifications. SignalR tracks presence and group membership. |
| Store uploads | [Garage](https://garagehq.deuxfleurs.fr/documentation/), [AWS SDK](https://docs.aws.amazon.com/sdk-for-net/) | The [storage provider](../architecture/file-storage.md) uses the S3 API to reach Garage in development. |
| Build a screen | [React](https://react.dev/), [TanStack Start](https://tanstack.com/start/latest), [TanStack Query](https://tanstack.com/query/latest) | The [web apps](../development/frontend-setup.md) share routing conventions, [server data](../development/frontend-state.md), [forms](../development/forms.md) and [components](../development/component-library.md). |
| Call an endpoint | [Hey API](https://heyapi.dev/openapi-ts/), [Scalar](https://scalar.com/) | Inspect HTTP requests at `/scalar/v1` in Development. OpenAPI drives the [TypeScript SDK](../integrations/typescript-sdk.md). See [AsyncAPI](../integrations/asyncapi.md) for events. |
| Trace a failure | [Serilog](https://serilog.net/), [OpenTelemetry](https://opentelemetry.io/docs/), [Grafana](https://grafana.com/docs/) | Serilog formats API console logs. OpenTelemetry exports [logs, traces and metrics](../development/telemetry-contract.md) from the API and both Node servers. [Follow an inquiry in Grafana](observability.md). |
| Test a change | [xUnit](https://xunit.net/), [Testcontainers](https://dotnet.testcontainers.org/), [Vitest](https://vitest.dev/), [Playwright](https://playwright.dev/) | [Choose a test suite](../development/testing.md) for a handler, database integration, component or browser journey. |

## Finding the right version

Check the version below before using an upstream example. For example,
[Wolverine’s transaction guide](https://wolverinefx.net/guide/durability/efcore/transactional-middleware)
describes several modes. Wallow selects lightweight transactions in
`api/src/Wallow.Api/Program.cs`. A bulk update executes outside the automatic
`SaveChangesAsync` transaction.

Each site build regenerates the tables below. They describe this revision’s
toolchain, local infrastructure and direct dependencies, including development
and test packages. A version pin alone does not establish that a project uses
a package. Registry links lead to package documentation and release history.

[!INCLUDE [Versions and references](../../.docfx/technology-stack.md)]
