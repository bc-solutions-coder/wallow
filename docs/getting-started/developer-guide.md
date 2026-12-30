# Wallow Developer Guide

## Getting Started

Choose one way to run Wallow. **[Aspire](#aspire)** starts the whole application.
Use **[manual Compose](#manual-compose)** when you want to debug individual processes
or keep the database across restarts. The two stacks compete for ports, including SMTP.
[Stop one before switching](#stop-or-switch).

### Prerequisites

- Git and a running Docker engine. Manual services also use the Docker Compose v2 plugin.
- Install the .NET SDK selected by [api/global.json](https://github.com/bc-solutions-coder/wallow/blob/main/api/global.json).
  Run `(cd api && dotnet --version)` to check the SDK against the pin.
- Use the Node major in [.nvmrc](https://github.com/bc-solutions-coder/wallow/blob/main/.nvmrc)
  and the pnpm version in [package.json](https://github.com/bc-solutions-coder/wallow/blob/main/package.json).
  Check with `node --version` and `pnpm --version`.

Clone [Wallow](https://github.com/bc-solutions-coder/wallow) or your fork.
Run the examples from the repository root in Bash. Install once for either path.

```bash
pnpm install --frozen-lockfile
```

### Aspire

```bash
pnpm backend
```

Open the dashboard login URL printed by the command. If the dashboard certificate
is missing, run `dotnet dev-certs https` and follow your OS's development certificate
trust instructions. The [AppHost](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.AppHost/Program.cs)
provisions containers, then runs `wallow-migrations` and `wallow-seeder` in order.
Both jobs should exit successfully. The API waits for the seeder, Valkey and Garage.
Auth and Web start once the API and Valkey are available.

Aspire injects the database, cache, storage endpoint and frontend environment.
Leave `docker/.env`, `pnpm backend:infra` and `pnpm dev` out of this path.
Continue to [verify the running app](#local-services). For local dashboards beyond
Aspire, see [optional telemetry](#optional-telemetry).

### Manual Compose

Use a local, disposable database. The standalone migration and seed workers write
to the database you specify. They need a connection string even if the API has its
own development settings.

**Prepare the containers.** Create `docker/.env` only if it doesn't exist.

```bash
test -f docker/.env || cp docker/.env.example docker/.env
```

Set `POSTGRES_PASSWORD`, `VALKEY_PASSWORD` and `GF_ADMIN_PASSWORD` in that file.
Compose checks the Grafana password even when you select other services.
For these examples, use simple alphanumeric values and the example's database name,
user and Garage settings. The commands below source the file as Bash. Only use your
own reviewed, shell-compatible local file. Never commit it.

```bash
docker compose -f docker/docker-compose.yml up -d --wait postgres valkey garage mailpit
```

For the full local infrastructure, use `pnpm backend:infra` **instead**. It also
starts Alloy, Grafana and a containerized docs site. Check readiness with
`docker compose -f docker/docker-compose.yml ps`. Neither option runs application
processes. For [virus scanning](../architecture/file-storage.md), add
`docker compose -f docker/docker-compose.yml --profile clamav up -d clamav`
and enable the scanner in [configuration](configuration.md#clamav-virus-scanning-optional).

**Prepare the database and start the API.** In the first terminal, use the same
values for the workers and the API. Each command waits for the previous one to succeed.

```bash
. ./docker/.env
export DOTNET_ENVIRONMENT=Development
export ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=$POSTGRES_DB;Username=$POSTGRES_USER;Password=$POSTGRES_PASSWORD;SSL Mode=Disable"
export ConnectionStrings__Redis="localhost:6379,password=$VALKEY_PASSWORD,abortConnect=false"

dotnet run --project api/src/Wallow.MigrationService &&
dotnet run --project api/src/Wallow.SeederService &&
dotnet run --project api/src/Wallow.Api
```

Development reads use the primary connection unless you configure
`ConnectionStrings__ReadReplicaConnection`. The
[development S3 settings](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/appsettings.Development.json)
match the public, local-only Garage values in
[the Compose example](https://github.com/bc-solutions-coder/wallow/blob/main/docker/.env.example).
If you customize the key pair, also set `Storage__S3__AccessKey` and
`Storage__S3__SecretKey` for the API. An existing volume with a different key ID
for the same name causes the entrypoint to stop. Check the original settings before restarting.

#### Start the frontends

Skip this step for API-only work. With the standalone API running, start Auth
in a second terminal. It proxies requests to the API.

```bash
WALLOW_API_INTERNAL_URL=http://localhost:5001 pnpm --filter ./apps/wallow-auth dev
```

Start Web in a third terminal. These development settings use the
[seeded Web client](https://github.com/bc-solutions-coder/wallow/blob/main/api/seed.json).
The browser visits Auth, while the [BFF](../integrations/bff-pattern.md) reads
discovery directly from the API. Keep `COOKIE_SECURE=false` exclusive to local HTTP.

```bash
. ./docker/.env
export OIDC_ISSUER=http://localhost:3002
export OIDC_METADATA_URL=http://localhost:5001/.well-known/openid-configuration
export OIDC_CLIENT_ID=wallow-web-client
export OIDC_CLIENT_SECRET=wallow-web-secret
export OIDC_REDIRECT_URI=http://localhost:3000/bff/callback
export OIDC_POST_LOGOUT_REDIRECT_URI=http://localhost:3000/
export BFF_API_BASE_URL=http://localhost:5001
export COOKIE_PASSWORD="$(node -p "require('node:crypto').randomBytes(32).toString('hex')")"
export COOKIE_SECURE=false
export REDIS_URL="redis://:$VALKEY_PASSWORD@localhost:6379"
pnpm --filter ./apps/wallow-web dev
```

Root `pnpm dev` launches both dev servers through Turbo. It supplies neither the
backend nor the BFF settings. The individual commands above pass each server
its own environment. See [frontend setup](../development/frontend-setup.md) for builds.

### Local services

Use `localhost` consistently for redirects and cookies. The table compares the
[AppHost](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.AppHost/Program.cs)
with [local Compose](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.yml)
plus the host processes above. In Aspire, follow the dashboard for assigned endpoints.

| Service | Aspire | Manual Compose |
| --- | --- | --- |
| Web | [Web](http://localhost:3000) | Same, after starting Web |
| Auth and public OIDC issuer | [Auth](http://localhost:3002) | Same, after starting Auth |
| API | [API readiness](http://localhost:5001/health/ready) | Same, after starting the API |
| PostgreSQL and Valkey | Assigned ports and credentials | `5432` and `6379` using `docker/.env` |
| Garage | Assigned S3 port | S3 on `3900` and admin API on `3903` |
| Mailpit | SMTP on `1025` and UI in dashboard | SMTP on `1025` and [inbox](http://localhost:8025) |
| ClamAV | `3310` | `3310` with the `clamav` profile |
| Alloy and Grafana | Optional, start separately | Full infrastructure includes OTLP gRPC on `4317`, HTTP on `4318` and [Grafana](http://localhost:3001) |
| [DocFX](http://localhost:5004) | Start separately | Full infrastructure serves the built site |

To serve documentation separately, run `dotnet tool restore`, `dotnet restore api/Wallow.slnx`
and `./scripts/docs-serve.sh`. Only one DocFX server can use port 5004 at a time.

**Check your setup.** Check API readiness, then open [Scalar](http://localhost:5001/scalar/v1).
Open Web and select **Get Started**. On a fresh, unmodified
[development seed](https://github.com/bc-solutions-coder/wallow/blob/main/api/seed.json),
use `admin@wallow.dev` and `Admin123!`. Confirm that Auth returns you to the dashboard.
Sign out and check that you return to Web's public home page. If the issuer rejects
the logout redirect, compare the entire URL with the seeded client, including
the trailing slash.
Use these public credentials only on an isolated local machine. The external
[minimal app](https://github.com/bc-solutions-coder/wallow/blob/main/apps/minimal-app/README.md#run-it-against-the-local-stack)
has its own registration and startup.

[AsyncAPI](http://localhost:5001/asyncapi) describes event contracts.
The [Hangfire dashboard](http://localhost:5001/hangfire) can return HTTP 401
to an anonymous browser even in development. For machine access, follow
[service accounts](../api/service-accounts.md).

### Optional telemetry

The AppHost sends API telemetry to Aspire. It configures Web and Auth to send
logs, metrics and traces to Alloy at `http://localhost:4318` using OTLP/HTTP
with Protobuf. It leaves the receiver for you to start.
To add Grafana to Aspire or the smaller Compose setup, prepare `docker/.env`
as in [manual Compose](#manual-compose), then run only the telemetry services.

```bash
docker compose -f docker/docker-compose.yml up -d --wait alloy grafana-lgtm
```

Sign in to [Grafana](http://localhost:3001) as `admin` with `GF_ADMIN_PASSWORD`.
See [observability](../operations/observability.md#local-development) for dashboards and queries.
To send all three servers to Grafana or your existing collector, use the standalone
processes in [Trace your first inquiry](observability.md).

### Stop or switch

- Press Ctrl+C in the AppHost terminal or in each terminal running a standalone process.
  Aspire assigns fresh database and cache resources on a new run. Garage uses named volumes.
- If you started Compose services, run `pnpm backend:infra:down`. If you enabled
  ClamAV, use `docker compose -f docker/docker-compose.yml --profile clamav down`.
  Both preserve volumes. Stop the local docs server before using Compose's docs site.
- If a port is busy or a dependency fails, check the dashboard or
  [troubleshooting guide](../operations/troubleshooting.md#1-infrastructure-issues)
  for the mode you started.

## Development checks

Run `dotnet restore api/Wallow.slnx` before the first backend test run.
Use `./scripts/run-tests.sh` for fast backend tests and `pnpm check` for the frontend.
Docker is required for the integration tier. See [testing](../development/testing.md)
for selecting suites and [Playwright](../development/testing-e2e.md) for end-to-end tests.
Use `pnpm lint:actions` for workflow changes. It runs separately from `pnpm check`.

### Turbo remote cache

Main CI uses the private Turbo cache through the existing GitHub `production` environment.
Developer machines use local Turbo caching. Every PR, including same-repository and fork PRs,
uses local/GitHub caches without the production environment or Tailscale credentials.

| Production secret                       | Purpose                                                                  |
| --------------------------------------- | ------------------------------------------------------------------------ |
| `TURBO_API`                             | Cache origin without a trailing slash; Turbo appends `/v8/artifacts/...` |
| `TURBO_TEAM`                            | Artifact namespace, which does not enforce authorization                 |
| `TURBO_TOKEN`                           | CI-only bearer credential checked by the cache server                    |
| `TURBO_REMOTE_CACHE_SIGNATURE_KEY`      | Independent random signing key used only by trusted CI                   |
| `TS_OAUTH_CLIENT_ID`, `TS_OAUTH_SECRET` | Connect the main runner to the tailnet as `tag:ci`                       |

The shared JS workflow selects remote caching only for a main push with complete configuration
and a reachable cache. Missing configuration, network failure and cache misses allow a local
build. Required validation and same-run artifacts still have to succeed.

Turbo signs remote uploads and verifies downloads. Missing or invalid signatures cause a cache
miss and rebuild. The signing key stays in `production`; do not distribute it or the CI bearer
token to developer machines. Local-only runs need neither secret.

The cache server is pinned to version 2.12.0 by digest. In that version,
`TURBO_REMOTE_CACHE_SIGNATURE_KEY=enabled` on the **server** only enables storage and return of
signature metadata. It is not the client's signing key. The server never verifies or creates
the HMAC; keeping the actual key off the server prevents it from signing altered entries.
Repeat the signed-hit, tampering and cold-build acceptance checks before changing server
versions. See [the cache deployment configuration](https://github.com/bc-solutions-coder/wallow/blob/main/docker/turbo-cache/docker-compose.yml).

Use `TURBO_CACHE=local:rw pnpm exec turbo run <task>` to explicitly select local caching.
`pnpm exec turbo run <task> --force` re-executes the task and updates the selected caches.

---

## Issue Tracking

Wallow tracks work with **GitHub Issues** on this repository, driven through the
[`gh` CLI](https://cli.github.com/):

```bash
gh issue list --state open                   # Find available work
gh issue view <number> --comments            # View issue details
gh issue edit <number> --add-assignee @me    # Claim work
gh issue comment <number> --body "..."       # Record a finding on the issue
gh issue close <number> --comment "..."      # Complete work
```

`docs/agents/issue-tracker.md` is the canonical description of the conventions, and
`docs/agents/triage-labels.md` maps the triage label vocabulary. `gh` infers the repository from
`git remote -v`, so a fresh machine needs nothing beyond `gh auth login`.

### Historical ticket IDs

References such as `Wallow-xxxx` come from a retired issue tracker. Use the
[archive lookup](https://github.com/bc-solutions-coder/wallow/blob/main/docs/agents/beads-archive/README.md)
to retrieve a specific record from Git history. Check GitHub Issues for current status.

---

## Architecture Overview

Wallow is a modular monolith. Each module owns its schema. Modules use shared contracts for
[Wolverine messages](../architecture/messaging.md) and service calls. For example, Branding
calls the storage provider to obtain a logo URL.

**Modules:** Identity, Branding, Storage, Notifications, Inquiries, ApiKeys

**Shared libraries:**
- `Wallow.Shared.Contracts` -- Cross-module events, service interfaces and DTOs
- `Wallow.Shared.Kernel` -- Base classes, multi-tenancy primitives, shared abstractions
- `Wallow.Shared.Api` -- Shared API extensions, settings, and health checks
- `Wallow.Shared.Infrastructure` -- Settings and AsyncAPI document generation
- `Wallow.Shared.Infrastructure.Core` -- Auditing, caching, messaging, persistence, middleware
- `Wallow.Shared.Infrastructure.BackgroundJobs` -- `IJobScheduler` over Hangfire
- `Wallow.Shared.Infrastructure.Plugins` -- Plugin loading and lifecycle

---

## Shared Infrastructure

Cross-cutting capabilities that were previously separate modules now live in `Wallow.Shared.Infrastructure` and are registered centrally. Modules access these through DI -- they don't reference other modules.

### Auditing (`Shared.Infrastructure.Core/Auditing/`)

Authentication and account-lifecycle events are recorded as append-only rows in a dedicated `auth_audit` schema via `AuthAuditDbContext`. Wolverine event handlers translate domain events (logins, lockouts, membership transitions, client lifecycle changes) into `AuthAuditRecord`s through `IAuthAuditService`; the catalogue of event types lives in [Audit events](../operations/audit-events.md). There is no automatic entity-change interceptor — a change worth auditing raises an explicit event.

**Registration:** `services.AddAuthAuditing(configuration)` registers the `AuthAuditDbContext` factory and `IAuthAuditService`.

### Background Jobs (`Shared.Infrastructure.BackgroundJobs/`)

A thin `IJobScheduler` abstraction (defined in `Shared.Kernel/BackgroundJobs/`) over Hangfire for fire-and-forget and recurring jobs. Modules inject `IJobScheduler` to enqueue work without depending on Hangfire directly.

**Registration:** `services.AddWallowBackgroundJobs()` registers `HangfireJobScheduler` as the `IJobScheduler` implementation.

---

## Project Structure

The solution file is `api/Wallow.slnx`; everything below is relative to the repository root.

```
api/src/
  Wallow.Api/                        # Host -- wires all modules together
  Wallow.AppHost/                    # .NET Aspire host (orchestrates API, infra, React apps)
  Wallow.MigrationService/           # Applies module migrations (used outside Development)
  Wallow.SeederService/              # Seeds tenants, roles, and the bootstrap admin
  Wallow.ServiceDefaults/            # Shared Aspire service defaults (telemetry, health, resilience)
  Modules/
    Identity/
      Wallow.Identity.Domain/
      Wallow.Identity.Application/
      Wallow.Identity.Infrastructure/
      Wallow.Identity.Api/
    ApiKeys/
    Branding/
    Inquiries/
    Notifications/
    Storage/
  Shared/
    Wallow.Shared.Contracts/                     # Cross-module events and DTOs
    Wallow.Shared.Kernel/                        # Base classes, multi-tenancy, shared abstractions
    Wallow.Shared.Api/                           # Shared API extensions, settings, health checks
    Wallow.Shared.Infrastructure/                # Settings and AsyncAPI document generation
    Wallow.Shared.Infrastructure.Core/           # Auditing, caching, messaging, persistence, middleware
    Wallow.Shared.Infrastructure.Plugins/        # Plugin loading and lifecycle
    Wallow.Shared.Infrastructure.BackgroundJobs/ # IJobScheduler / Hangfire


api/tests/
  Wallow.Api.Tests/
  Wallow.AppHost.Tests/
  Wallow.Architecture.Tests/
  Wallow.Shared.Kernel.Tests/
  Wallow.Shared.Infrastructure.Tests/
  Wallow.Tests.Common/               # Shared test utilities, fixtures, factories
  Benchmarks/                        # BenchmarkDotNet projects
  Modules/
    {Module}/
      Wallow.{Module}.Tests/         # One test project per module, with per-layer subfolders
```

Each module has a **single** `Wallow.{Module}.Tests` project rather than one project per layer; domain, application, and infrastructure tests live in subfolders inside it. Identity additionally has `Wallow.Identity.IntegrationTests` — the only project dedicated entirely to integration tests, but not the only place they live. Integration tests are selected by the `[Trait("Category", "Integration")]` marker, which appears across multiple assemblies, so `./scripts/run-tests.sh integration` runs the whole solution rather than one project.

---

## Module Architecture

Every module follows Clean Architecture with four layers:

```
Domain         -> Entities, Value Objects, Domain Events. Zero dependencies.
Application    -> Commands, Queries, Handlers, DTOs, Interfaces. Depends on Domain.
Infrastructure -> EF Core, Consumers, external services. Implements Application interfaces.
Api            -> Controllers, request/response contracts. Depends on Application.
```

### Dependency Rules

- **Domain** references nothing.
- **Application** references Domain only.
- **Infrastructure** references Application and Domain.
- **Api** references Application only.
- Modules never reference each other directly. Cross-module communication goes through `Shared.Contracts` events.
- **Api** never references **Infrastructure** directly. It consumes Application interfaces.

---

## Adding a New Module

Use [module creation](../architecture/module-creation.md) for the project layout,
registration, controller map, feature flag, migrations and tests. The API loads
enabled modules. The migration worker uses the full registry, even for disabled modules.

## Cross-Module Communication

Modules communicate through integration events published over Wolverine (in-memory bus). Events are defined in `Shared.Contracts`.

### Defining an Event

In `api/src/Shared/Wallow.Shared.Contracts/Inquiries/Events/`:

```csharp
public record SubmissionCreatedEvent(Guid SubmissionId, Guid UserId, DateTime OccurredAt);
```

Events are facts. Name them in past tense. They are not commands.

### Publishing

From any handler:

```csharp
await bus.PublishAsync(new SubmissionCreatedEvent(submission.Id, submission.UserId, DateTime.UtcNow));
```

### Consuming

In the consuming module's Infrastructure layer, create a handler. Wolverine discovers it by convention:

```csharp
public static class SubmissionCreatedEventHandler
{
    public static async Task HandleAsync(
        SubmissionCreatedEvent @event,
        IEmailService emailService,
        CancellationToken ct)
    {
        // React to the event
    }
}
```

---

## Commands and Queries

Wolverine acts as the CQRS mediator. No marker interfaces required.

### Command (Write)

`Application/Commands/CreateSubmission/CreateSubmissionCommand.cs`:
```csharp
public record CreateSubmissionCommand(Guid UserId, string Subject, string Body);
```

`Application/Commands/CreateSubmission/CreateSubmissionHandler.cs`:
```csharp
public static class CreateSubmissionHandler
{
    public static async Task<Result<SubmissionDto>> HandleAsync(
        CreateSubmissionCommand command,
        ISubmissionRepository repository,
        CancellationToken ct)
    {
        // ...
    }
}
```

### Query (Read)

Same pattern in `Application/Queries/`. For read-heavy queries, inject `IReadDbContext<{Module}DbContext>` and project straight to the DTO.

### Validation

FluentValidation validators are auto-discovered by Wolverine middleware:

```csharp
public class CreateSubmissionCommandValidator : AbstractValidator<CreateSubmissionCommand>
{
    public CreateSubmissionCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Subject).NotEmpty();
    }
}
```

### Controller

```csharp
[HttpPost]
public async Task<IActionResult> CreateSubmission([FromBody] CreateSubmissionRequest request)
{
    var result = await _bus.InvokeAsync<Result<SubmissionDto>>(
        new CreateSubmissionCommand(request.UserId, request.Subject, request.Body));
    return result.ToActionResult();
}
```

---

## Multi-Tenancy

Tenant isolation is enforced at three layers.

### 1. Middleware

`TenantResolutionMiddleware` (in `Identity.Infrastructure/MultiTenancy/`) reads the `org_id` claim from the JWT and populates `ITenantContext` for the request scope.

### 2. Entity Marking

Domain entities that are tenant-scoped implement `ITenantScoped` from `Shared.Kernel`:

```csharp
public interface ITenantScoped
{
    TenantId TenantId { get; set; }
}
```

### 3. Query Filters

EF Core global query filters are applied by the `TenantAwareDbContext<T>` base class, not per entity. A module's `OnModelCreating` calls the inherited helper once:

```csharp
ApplyTenantQueryFilters(modelBuilder);
```

`HasQueryFilter` appears in exactly two files in `api/src` — `TenantAwareDbContext.cs` and Identity's `IdentityDbContext.cs` — and a module should never add a third. This scopes all queries to the current tenant automatically. To bypass (admin scenarios), use `.IgnoreQueryFilters()`.

### 4. Save Interceptor

`TenantSaveChangesInterceptor` automatically stamps `TenantId` on new entities and prevents modification of `TenantId` on updates.

### Raw SQL

Query filters only apply to LINQ over the DbContext. Any raw SQL you write must filter by tenant explicitly:

```sql
WHERE tenant_id = @TenantId
```

Pass `_tenantContext.TenantId.Value` as the parameter.

---

## Database

Each module owns its own schema. Migrations are per-module.

### Running Migrations

Follow [database migrations](../development/database-migrations.md) when changing a schema.
For local startup, [Aspire](#aspire) runs the migration worker automatically.
In [manual Compose](#manual-compose) you run it before seeding. Only the `Testing`
environment runs migrations inside the API.

### Write vs. Read Strategy

- **Writes**: EF Core through repositories.
- **Reads**: EF Core as well, through the `NoTracking` read context registered by `AddReadDbContext<T>()`, which routes to the read replica when `ReadReplicaConnection` is configured.

---

## Naming Conventions

| Item | Convention | Example |
|------|------------|---------|
| Projects | `Wallow.{Module}.{Layer}` | `Wallow.Inquiries.Domain` |
| Commands | Verb + Noun + Command | `CreateSubmissionCommand` |
| Queries | Get + Noun + Query | `GetSubmissionByIdQuery` |
| Handlers | Command/Query name + Handler | `CreateSubmissionHandler` |
| Events | Noun + PastTense + Event | `SubmissionCreatedEvent` |
| DTOs | Noun + Dto | `SubmissionDto` |
| Requests | Verb + Noun + Request | `CreateSubmissionRequest` |
| Responses | Noun + Response | `SubmissionResponse` |
| DB Schemas | snake_case module name | `inquiries`, `identity` |

One class per file. File name matches class name. Commands and queries get their own folder:

```
Commands/
  CreateSubmission/
    CreateSubmissionCommand.cs
    CreateSubmissionHandler.cs
```

---

## Request Flow

```
HTTP Request
  -> Controller (Api)
  -> Command/Query (Application)
  -> Wolverine IMessageBus
  -> Handler (Application)
  -> Repository (Infrastructure, via interface)
  -> DTO (Application)
  -> Response (Api)
  -> HTTP Response
```

Validation runs automatically before handlers via Wolverine's FluentValidation middleware.

---

## Testing

### Test Infrastructure

Wallow uses **xUnit** as the test framework, **AwesomeAssertions** for readable assertions, and **Testcontainers** for integration tests that need real infrastructure (PostgreSQL, Valkey).

Shared test utilities live in `api/tests/Wallow.Tests.Common/`, including:
- `WallowApiFactory` -- `WebApplicationFactory` configured with Testcontainers
- `DatabaseFixture`, `RedisFixture` -- reusable xUnit fixtures
- `Builders/`, `Fakes/`, `Helpers/` -- test data builders and utilities

### Unit Tests

Test handlers in isolation. Mock repositories and services:

```csharp
[Fact]
public async Task Should_create_submission()
{
    // Arrange
    var repo = Substitute.For<ISubmissionRepository>();
    var command = new CreateSubmissionCommand(userId, "Help needed", "I cannot log in.");

    // Act
    var result = await CreateSubmissionHandler.HandleAsync(command, repo, CancellationToken.None);

    // Assert
    result.IsSuccess.Should().BeTrue();
    await repo.Received(1).SaveChangesAsync();
}
```

### Integration Tests

Use `WallowApiFactory` with Testcontainers:

```csharp
public class InquiriesControllerTests : IClassFixture<WallowApiFactory>
{
    private readonly HttpClient _client;

    public InquiriesControllerTests(WallowApiFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Submit_returns_200()
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync("/v1/inquiries", request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
```

### Architecture Tests

`Wallow.Architecture.Tests` validates structural rules (e.g., modules do not reference each other, dependency direction is correct). These run as part of the standard test suite.

---

## Technology Stack

| Purpose | Technology |
|---------|------------|
| Framework | .NET 11 |
| Database | PostgreSQL 18 |
| ORM | EF Core |
| CQRS & Messaging | Wolverine (mediator + in-memory bus) |
| Logging | Serilog |
| Real-time | SignalR |
| Validation | FluentValidation |
| Identity / Auth | ASP.NET Core Identity + OpenIddict |
| Caching | Valkey (Redis-compatible) |
| Object Storage | GarageHQ (S3-compatible) |
| Testing | xUnit, Testcontainers, AwesomeAssertions |

---

## Troubleshooting

Start with [local services](#local-services) to identify which process owns each endpoint.
Use [infrastructure diagnostics](../operations/troubleshooting.md#1-infrastructure-issues)
to check database and cache connections. See [test failures](../operations/troubleshooting.md#5-test-failures)
for problems with disposable test containers.
