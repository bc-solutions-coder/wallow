# Wallow backend

Wallow is a .NET 11 [modular monolith](../docs/architecture/overview.md).
The API can host all five business modules in one process. Each owns its
domain rules, PostgreSQL schema and HTTP actions. Modules communicate through public
contracts for Wolverine events and service interfaces. For example, Branding calls
the storage provider for logo URLs. EF global query filters use `TenantId` to isolate
tenant-scoped rows. Authentication can establish the tenant from claims or
[an API key](src/Modules/Identity/README.md#api-keys-v1identityauthkeys).

## Layout

```
src/
├── Wallow.Api/                  # REST API host: modules, Wolverine, OpenIddict resource server
├── Wallow.AppHost/              # .NET Aspire host orchestrating the API, React apps, and infra
├── Wallow.MigrationService/     # Applies EF migrations for all module DbContexts
├── Wallow.Modules.Registry/     # Module list shared by the API and migration worker
├── Wallow.SeederService/        # Seeds roles, scopes, admin, and OIDC clients from seed.json
├── Wallow.ServiceDefaults/      # Aspire defaults: telemetry, health checks, resilience
├── Wallow.TelemetryGateway/     # Telemetry ingestion and operator access
├── Modules/
│   ├── Identity/                # Auth, API keys, users, organizations, RBAC
│   ├── Storage/                 # File storage (S3-compatible)
│   ├── Notifications/           # In-app, email, SMS, and push notifications
│   ├── Inquiries/               # Contact-form inquiry submission
│   └── Branding/                # Per-client login branding
└── Shared/
    ├── Wallow.Shared.Contracts/                 # Cross-module events, commands and interfaces
    ├── Wallow.Shared.Kernel/                    # DDD building blocks, multi-tenancy, JWT claim helpers
    ├── Wallow.Shared.Api/                       # Shared API utilities (Result → IActionResult, health check)
    ├── Wallow.Shared.Infrastructure/            # Settings framework and module coordination
    ├── Wallow.Shared.Infrastructure.Core/       # Persistence, caching, and messaging
    ├── Wallow.Shared.Infrastructure.BackgroundJobs/  # Hangfire-backed IJobScheduler
    └── Wallow.Shared.Infrastructure.Plugins/    # Plugin loading and extension points
```

Each module builds one runtime assembly from `src/Modules/{Name}/Wallow.{Name}/`.
Operations live in `Features/{Operation}/`. [Identity](src/Modules/Identity/README.md#architecture)
groups them under `Features/{Resource}/{Operation}/`, including API keys. Namespaces such
as `Wallow.Identity.Api.Controllers` still identify responsibilities inside the runtime.
Inquiries also publishes an event-only contracts project. Architecture tests check project
references and namespace boundaries. The React apps in `../apps/` provide the UIs.

[Identity architecture](../docs/adr/0001-identity-behind-the-oidc-seam.md) ·
[Module creation](../docs/architecture/module-creation.md)

## What's inside

| Area | How it works |
|------|--------------|
| Vertical Slice Architecture | One folder per operation, with the action, local types and any validator and handler together |
| A-Frame Architecture | Handlers or services coordinate I/O around decisions made by domain code. See [inquiry status changes](src/Modules/Inquiries/README.md#change-a-rule-or-a-query). |
| Domain-Driven Design | Entities, value objects, domain events, bounded contexts |
| CQRS | Wolverine dispatches commands and queries. A slice can also call a module service directly. |
| Multi-tenancy | Row-level isolation via `TenantId` global query filters, tenant resolved from JWT claims, global-admin or operator override via `X-Tenant-Id` |
| Events | Wolverine in-process delivery with PostgreSQL message storage |
| Identity & RBAC | OpenIddict + ASP.NET Core Identity with roles granted per organization |
| Real-time | SignalR presence and server-sent events for notifications |
| Observability | Serilog structured logging, OpenTelemetry tracing, [Grafana dashboards](../docs/operations/observability.md) |
| Audit trail | Entity change auditing via Audit.NET |
| Background jobs | `IJobScheduler` backed by Hangfire |

## Tech stack

| Purpose | Technology |
|---------|------------|
| Framework | .NET 11 |
| Database | PostgreSQL 18 |
| ORM | EF Core (module contexts default to `NoTracking`, with explicit tracking for updates) |
| CQRS & messaging | Wolverine |
| Caching | Valkey (Redis-compatible) |
| Identity | OpenIddict + ASP.NET Core Identity |
| Real-time | SignalR and SSE |
| Validation | FluentValidation |
| Logging & tracing | Serilog, OpenTelemetry |
| Testing | xUnit, Testcontainers, AwesomeAssertions |

## Running

Use the [developer guide](../docs/getting-started/developer-guide.md#getting-started)
for Aspire or [manual Compose](../docs/getting-started/developer-guide.md#manual-compose)
to debug the API separately. Both paths prepare the database before starting the API.
Only the `Testing` environment applies migrations inside the API.

See [database migrations](../docs/development/database-migrations.md) and
[backend checks](AGENTS.md#checks).

## Testing

`tests/` contains xUnit suites for unit, integration and architecture checks,
shared `Wallow.Tests.Common` helpers and a BenchmarkDotNet project.

From the repo root:

```bash
./scripts/run-tests.sh                    # fast suites, coverage runsettings applied
./scripts/run-tests.sh all                # the same plus every Category=Integration test (needs Docker)
./scripts/run-tests.sh identity           # Identity unit tests
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration
```

A bare run excludes `Category=Integration`. Use `./scripts/run-tests.sh api integration`
to run the API integration suite, including Wolverine handler compilation.
The script applies
`api/tests/coverage.runsettings`, which excludes generated code from coverage.

Details: [Testing guide](../docs/development/testing.md)

## Configuration

The API reads `appsettings.json` and `appsettings.{Environment}.json`. Use local user
secrets for development credentials and `Section__Key` environment variables for overrides.

| Area | What it controls |
|------|------------------|
| Database | PostgreSQL and Valkey connection strings |
| Email | SMTP host, port, TLS, sender defaults |
| Storage | S3 endpoint, bucket, ClamAV virus scanning |
| Observability | OpenTelemetry OTLP endpoints, service name |

See the [configuration guide](../docs/getting-started/configuration.md) for environment settings.

## Telemetry in a fork

Follow [Trace your first inquiry](../docs/getting-started/observability.md) to run migrations and seeding, select a direct collector and verify a renamed API. ServiceDefaults owns the SDK providers. Modules can follow [the inquiry example](../docs/development/telemetry-contract.md#extend-the-inquiry-example) without registering a new provider or collector route.
