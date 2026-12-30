# Module Creation Guide

This walkthrough follows a new tenant-scoped module with commands, queries and
persistence. Compare Inquiries for that pattern, Storage for an instance command
handler, or Branding for direct service calls. Identity uses ASP.NET Core Identity
and owns API keys, including their routes and the `identity.api_keys` table.

---

## Prerequisites

Before creating a new module:

- Understand Clean Architecture layers (Domain, Application, Infrastructure, Api)
- Review a comparable feature under `api/src/Modules/` and its tests under `api/tests/Modules/`.
- Choose a PascalCase module name and a lowercase PostgreSQL schema name.
- Identify primary entities and their relationships
- Determine if the module needs database persistence (EF Core) or is stateless

The [registry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
lists Identity, Branding, Notifications, Storage and Inquiries. Check whether an existing module
already owns the new capability before adding another project group.

---

## Quick Start Checklist

| Step | Action |
|------|--------|
| 1 | Create 4 class library projects |
| 2 | Configure project references |
| 3 | Create Domain layer (IDs, entities, events) |
| 4 | Create Application layer (commands, queries, handlers, interfaces) |
| 5 | Create Infrastructure layer (DbContext, repositories, DI extensions) |
| 6 | Create API layer (controllers, request/response contracts) |
| 7 | Implement `IWallowModule`, update project references, the registry and the API controller map |
| 8 | Add feature flag to `appsettings.json` |
| 9 | Create database migration |
| 10 | Add tests |
| 11 | Define integration events in `Shared.Contracts` (if needed) |

---

## Step 1: Create Project Structure

Create 4 class library projects following the naming convention `Wallow.{Module}.{Layer}`:

```bash
mkdir -p api/src/Modules/{Module}

dotnet new classlib -n Wallow.{Module}.Domain -o api/src/Modules/{Module}/Wallow.{Module}.Domain
dotnet new classlib -n Wallow.{Module}.Application -o api/src/Modules/{Module}/Wallow.{Module}.Application
dotnet new classlib -n Wallow.{Module}.Infrastructure -o api/src/Modules/{Module}/Wallow.{Module}.Infrastructure
dotnet new classlib -n Wallow.{Module}.Api -o api/src/Modules/{Module}/Wallow.{Module}.Api

dotnet sln api/Wallow.slnx add api/src/Modules/{Module}/*/*.csproj
```

Run from the repository root after replacing `{Module}` with the module name.
Add the four new projects to `api/Wallow.slnx`. The directory layout below
is a starting point for a module like Inquiries.

**Directory structure:**

```
api/src/Modules/{Module}/
├── Wallow.{Module}.Domain/
│   ├── Identity/              # Strongly-typed IDs
│   ├── Entities/              # Domain entities and aggregate roots
│   ├── Enums/                 # Enumerations
│   ├── Events/                # Domain events
│   ├── ValueObjects/          # Value objects (optional)
│   └── Exceptions/            # Custom exceptions (optional)
│
├── Wallow.{Module}.Application/
│   ├── Commands/              # CQRS command handlers
│   ├── Queries/               # CQRS query handlers
│   ├── DTOs/                  # Data transfer objects
│   ├── Interfaces/            # Repository contracts
│   ├── EventHandlers/         # Domain-to-integration event bridges
│   ├── Extensions/            # Application layer DI registration
│   ├── Mappings/              # Entity-to-DTO mappings (optional)
│   └── Validators/            # FluentValidation validators (optional)
│
├── Wallow.{Module}.Infrastructure/
│   ├── Extensions/            # DI registration and module extensions
│   ├── Persistence/           # DbContext, repositories
│   │   ├── Configurations/    # EF Core entity configurations
│   │   └── Repositories/      # Repository implementations
│   └── Migrations/            # EF Core migrations
│
└── Wallow.{Module}.Api/
    ├── Controllers/           # API endpoints
    └── Contracts/             # Request/Response DTOs
```

---

## Step 2: Configure Project References

Start with these project references for a new module. Compare the corresponding Inquiries projects for the full build configuration.

**Domain** depends on `Shared.Kernel`.

```xml
<ItemGroup>
  <ProjectReference Include="..\..\..\Shared\Wallow.Shared.Kernel\Wallow.Shared.Kernel.csproj" />
</ItemGroup>
```

**Application** references Domain, `Shared.Kernel`, and `Shared.Contracts`:

```xml
<ItemGroup>
  <ProjectReference Include="..\Wallow.{Module}.Domain\Wallow.{Module}.Domain.csproj" />
  <ProjectReference Include="..\..\..\Shared\Wallow.Shared.Kernel\Wallow.Shared.Kernel.csproj" />
  <ProjectReference Include="..\..\..\Shared\Wallow.Shared.Contracts\Wallow.Shared.Contracts.csproj" />
</ItemGroup>
<ItemGroup>
  <PackageReference Include="FluentValidation" />
  <PackageReference Include="FluentValidation.DependencyInjectionExtensions" />
  <PackageReference Include="WolverineFx" />
</ItemGroup>
```

Include `WolverineFx` for the `IMessageBus` used by the domain event bridge in Step 4.

**Infrastructure** references Domain, Application, and `Shared.Infrastructure`:

```xml
<ItemGroup>
  <PackageReference Include="Microsoft.EntityFrameworkCore" />
  <PackageReference Include="Npgsql.EntityFrameworkCore.PostgreSQL" />
  <PackageReference Include="Microsoft.EntityFrameworkCore.Design">
    <PrivateAssets>all</PrivateAssets>
    <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
  </PackageReference>
  <!-- Add only what the module actually uses: -->
  <PackageReference Include="StackExchange.Redis" />  <!-- direct Valkey access -->
  <PackageReference Include="WolverineFx" />          <!-- publishing integration events from Infrastructure -->
</ItemGroup>
<ItemGroup>
  <ProjectReference Include="..\Wallow.{Module}.Domain\Wallow.{Module}.Domain.csproj" />
  <ProjectReference Include="..\Wallow.{Module}.Application\Wallow.{Module}.Application.csproj" />
  <ProjectReference Include="..\..\..\Shared\Wallow.Shared.Infrastructure\Wallow.Shared.Infrastructure.csproj" />
</ItemGroup>
```

Include direct references to `StackExchange.Redis` and `WolverineFx` only when the Infrastructure project uses them.

**Api** should reference Application and `Shared.Api`.

```xml
<ItemGroup>
  <FrameworkReference Include="Microsoft.AspNetCore.App" />
</ItemGroup>
<ItemGroup>
  <ProjectReference Include="..\Wallow.{Module}.Application\Wallow.{Module}.Application.csproj" />
  <ProjectReference Include="..\..\..\Shared\Wallow.Shared.Api\Wallow.Shared.Api.csproj" />
</ItemGroup>
```

`Wallow.Shared.Api` supplies the `ToActionResult()` extension. Register services in
Infrastructure through the module's `IWallowModule` implementation. Keep the new Api
project independent of its own Infrastructure. `Wallow.Identity.Api` has an existing
Infrastructure reference for its Identity-specific services.

---

## Step 3: Create Domain Layer

### Strongly-Typed ID

Use a strongly typed ID implementing `IStronglyTypedId<T>` for the new aggregate.

```csharp
// Identity/{Entity}Id.cs
using Wallow.Shared.Kernel.Identity;

namespace Wallow.{Module}.Domain.Identity;

public readonly record struct {Entity}Id(Guid Value) : IStronglyTypedId<{Entity}Id>
{
    public static {Entity}Id Create(Guid value) => new(value);
    public static {Entity}Id New() => new(Guid.NewGuid());
}
```

### Domain Entity

Aggregate roots extend `AggregateRoot<TId>` and implement `ITenantScoped` for multi-tenancy. Use factory methods instead of public constructors. Raise domain events from entity methods.

Key conventions:
- Private parameterless constructor for EF Core
- `Create()` static factory method that validates input and raises a domain event
- Pass a timestamp from `TimeProvider` to `SetCreated(timeProvider.GetUtcNow())` and `SetUpdated(timeProvider.GetUtcNow())`. Both accept an optional user ID as the second argument.
- Throw `BusinessRuleException` for domain rule violations

### Domain Event

Domain events are simple records extending `DomainEvent`:

```csharp
// Events/{Entity}CreatedDomainEvent.cs
using Wallow.Shared.Kernel.Domain;

namespace Wallow.{Module}.Domain.Events;

public sealed record {Entity}CreatedDomainEvent(Guid {Entity}Id, string Name) : DomainEvent;
```

---

## Step 4: Create Application Layer

### Handler shape

Prefer a public sealed class with a primary constructor for new commands and queries
when it fits the surrounding code. Both static and instance handlers are in use.
Wolverine discovers handlers in [registered assemblies](messaging.md#handlers).
Folder names organize the code and do not determine discovery.

| Example | Shape | Dependencies |
|---------|-------|--------------|
| Storage `Commands/UploadFile/UploadFileHandler` | Instance | Constructor |
| Inquiries `Commands/SubmitInquiry/SubmitInquiryHandler` | Static | Method parameters |
| Inquiries `EventHandlers/EmailVerifiedInquiryLinkHandler` | Static | Method parameters |
| Branding Infrastructure `Handlers/ClientRegisteredHandler` | Instance | Constructor |

### Command and Handler

The example uses a record and an instance handler.

```csharp
// Commands/Create{Entity}/Create{Entity}Command.cs
public sealed record Create{Entity}Command(string Name);
```

```csharp
// Commands/Create{Entity}/Create{Entity}Handler.cs
public sealed class Create{Entity}Handler(
    I{Entity}Repository repository,
    TimeProvider timeProvider)
{
    public async Task<Result<{Entity}Dto>> Handle(
        Create{Entity}Command command,
        CancellationToken cancellationToken)
    {
        {Entity} entity = {Entity}.Create(command.Name, timeProvider);
        await repository.AddAsync(entity, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return Result.Success(entity.ToDto());
    }
}
```

### Query and Handler

Start with the repository for the owning module. For example, `GetInquiriesHandler`
uses `IInquiryRepository`, whose implementation queries the ordinary `InquiriesDbContext`.
A no-tracking query stays on that connection. The separate `IReadDbContext<T>` factory
can select a [read replica](../development/database-development.md#read-replicas).
Before using it, verify tenant initialization and acceptable replication lag.

### Repository Interface

Define repository contracts in the Application layer:

```csharp
// Interfaces/I{Entity}Repository.cs
public interface I{Entity}Repository
{
    Task<{Entity}?> GetByIdAsync({Entity}Id id, CancellationToken cancellationToken = default);
    Task AddAsync({Entity} entity, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
```

### DTOs and Mappings

DTOs are sealed records in the `DTOs/` folder. Mapping extension methods live in `Mappings/{Entity}Mappings.cs` and convert entities to DTOs via `ToDto()` extension methods.

### Validators

Use FluentValidation. Validators are auto-registered via `AddValidatorsFromAssembly` in the Application extensions.

### Domain Event Handler (Bridge to Integration Events)

Domain event handlers in the Application layer translate domain events into integration events for cross-module consumption:

```csharp
public static class {Entity}CreatedDomainEventHandler
{
    public static async Task HandleAsync(
        {Entity}CreatedDomainEvent domainEvent,
        IMessageBus bus,
        CancellationToken cancellationToken)
    {
        await bus.PublishAsync(new {Entity}CreatedEvent
        {
            {Entity}Id = domainEvent.{Entity}Id,
            Name = domainEvent.Name,
        });
    }
}
```

### Application Extensions

Register validators in an extension method:

```csharp
// Extensions/ApplicationExtensions.cs
public static class ApplicationExtensions
{
    public static IServiceCollection Add{Module}Application(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(ApplicationExtensions).Assembly);
        return services;
    }
}
```

---

## Step 5: Create Infrastructure Layer

### DbContext

Each module owns its own PostgreSQL schema (lowercase module name), written once as the
`internal const string Schema` on the module's `IWallowModule` implementation (Step 7). Every other
consumer — `HasDefaultSchema`, `MigrationsHistoryTable`, the design-time factory and the module's own
`SchemaName` property — refers to that constant, so the compiler rather than a convention keeps them
equal. Extend `TenantAwareDbContext<TContext>` — do **not** hand-roll the multi-tenancy plumbing:

```csharp
public sealed class {Module}DbContext : TenantAwareDbContext<{Module}DbContext>
{
    public {Module}DbContext(DbContextOptions<{Module}DbContext> options)
        : base(options)
    {
        ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema({Module}Module.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof({Module}DbContext).Assembly);

        ApplyTenantQueryFilters(modelBuilder);
    }
}
```

The base class (`api/src/Shared/Wallow.Shared.Infrastructure.Core/Persistence/TenantAwareDbContext.cs`)
owns the multi-tenancy machinery: `ApplyTenantQueryFilters` walks the model and adds the
`WHERE tenant_id = …` filter to every `ITenantScoped` entity via expression trees, and the context
tracks the current tenant through `SetTenant`/`CurrentTenantId`. You call it; you do not reimplement
it. `NoTracking` is the repo-wide default — mutations attach explicitly.

All four optional modules extend this base class. Identity is the exception only because it must
extend `AspNetIdentityDbContext`, so it implements `ITenantAwareContext` directly instead.

See `InquiriesDbContext` for the reference implementation this snippet is drawn from.

### Entity Configuration

EF Core entity configurations follow these conventions:
- Table names: lowercase, plural (e.g., `invoices`)
- Column names: snake_case (e.g., `created_at`, `tenant_id`)
- Primary key: use `StronglyTypedIdConverter<TId>()` with `ValueGeneratedNever()`
- Map `TenantId` with `StronglyTypedIdConverter<TenantId>` as Inquiries does
- Always add an index on `tenant_id`
- Always call `builder.Ignore(e => e.DomainEvents)`

### Repository Implementation

Keep contracts in Application and implementations in Infrastructure. Inquiries places
`IInquiryRepository` under `Application/Interfaces/` and `InquiryRepository` under
`Infrastructure/Persistence/Repositories/`. Identity places `ApiKeyRepository` under
`Infrastructure/Repositories/`. Follow the owning module's layout.

### Enum storage

Check the EF configuration and migration snapshot before changing an enum.
`InvitationConfiguration` maps Identity invitation status to a string of at most
50 characters. Inquiries stores `Inquiry.Status` as an integer in
`InquiriesDbContextModelSnapshot`. For new string mappings, specify a length.
For numeric mappings, keep persisted values stable. Plan a data migration before
renaming stored strings or changing the representation.

### Design-Time Factory

Follow [InquiriesDbContextFactory](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Inquiries/Wallow.Inquiries.Infrastructure/Persistence/InquiriesDbContextFactory.cs)
to implement `IDesignTimeDbContextFactory<{Module}DbContext>`. Configure Npgsql and
the migration history schema, then construct the context from the resulting options.
Keep credentials out of source control.

### Infrastructure Extensions

Two extension classes in the Infrastructure layer:

**`{Module}InfrastructureExtensions.cs`** registers the DbContext (with `TenantSaveChangesInterceptor`), repositories, and any module-specific services. Pool sizes and the connection string come from configuration (`Database:MaxPoolSize`, `Database:MinPoolSize`, `ConnectionStrings:DefaultConnection`):

```csharp
services.AddPooledDbContextFactory<{Module}DbContext>((sp, options) =>
{
    NpgsqlConnectionStringBuilder builder = new(defaultConnectionString)
    {
        MaxPoolSize = maxPoolSize,
        MinPoolSize = minPoolSize
    };
    options.UseNpgsql(builder.ConnectionString, npgsql =>
    {
        // Each module keeps its migration history table in its own schema
        npgsql.MigrationsHistoryTable("__EFMigrationsHistory", {Module}Module.Schema);
        npgsql.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(30),
            errorCodesToAdd: null);
        npgsql.CommandTimeout(30);
    });
    options.AddInterceptors(sp.GetRequiredService<TenantSaveChangesInterceptor>());
});

services.AddTenantAwareScopedContext<{Module}DbContext>();
services.AddReadDbContext<{Module}DbContext>(configuration);
```

Use the pooled factory with `AddTenantAwareScopedContext<T>` for
`TenantAwareDbContext<T>`. On each checkout the helper calls `SetTenant` with the
resolved `ITenantContext` or the `AmbientTenant.Current` fallback. A plain
`AddDbContext` registration skips this step. Identity implements `ITenantAwareContext`
directly and binds the tenant in its own scoped factory. The separate
`AddReadDbContext<T>` registration does not redirect ordinary queries.

Define the module's error catalog at `Wallow.{Module}.Domain/Errors/{Module}Errors.cs`
following [catalog ownership](../development/api-development.md#catalog-ownership).
`ModuleErrorCatalogTests` calls each registry module's `AddServices` directly and verifies
that every catalog declared in its Domain assembly is registered. Module feature flags do
not hide a missing registration from this check.

**`{Module}ModuleExtensions.cs`** provides the single entry point the module's `IWallowModule`
implementation calls from `AddServices` (Step 7):

```csharp
public static IServiceCollection Add{Module}Module(
    this IServiceCollection services, IConfiguration configuration)
{
    services.AddErrorCatalog(typeof({Module}Errors));
    services.Add{Module}Application();
    services.Add{Module}Infrastructure(configuration);
    return services;
}
```

Keep migration work out of service registration. See [Step 9](#step-9-create-database-migration)
for the migration worker and Testing host.

---

## Step 6: Create API Layer

### Controller

For this module, use Wolverine's `IMessageBus` to dispatch commands and queries.
- Use a URL version segment, such as `[Route("v{version:apiVersion}/inquiries")]`.
  The direct route is `/v1/inquiries`. Include a deployment prefix only when configured
  through `PathBase` or an upstream proxy.
- Annotate with `[Authorize]`, `[Tags("{Entities}")]`, `[Produces("application/json")]`
- Map Application DTOs to API-layer response records in the controller
- Use `Result<T>` from `Wallow.Shared.Kernel.Results` and convert with `.ToActionResult()`

### Request/Response Contracts

Define sealed records in the `Contracts/` folder. Keep them separate from Application DTOs so the API contract can evolve independently.

---

## Step 7: Implement IWallowModule and Add It to the Registry

The API and migration worker read the same registry. The API also needs the
controller assembly map so it can remove disabled modules' endpoints.

1. Create `Modules/{Module}Module.cs` in the Infrastructure layer, implementing
   `Wallow.Shared.Infrastructure.Modules.IWallowModule`:

```csharp
public sealed class {Module}Module : IWallowModule
{
    /// <summary>
    /// The one place this module's Postgres schema name is written.
    /// </summary>
    internal const string Schema = "{modulename}";

    public string Name => "{Module}";

    public bool IsCore => false;

    public IReadOnlyList<Assembly> HandlerAssemblies =>
    [
        typeof(Create{Entity}Handler).Assembly,  // the .Application assembly
        typeof({Module}Module).Assembly,         // the .Infrastructure assembly
    ];

    public IReadOnlyList<Type> DbContextTypes => [typeof({Module}DbContext)];

    public string SchemaName => Schema;

    public IServiceCollection AddServices(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        return services.Add{Module}Module(configuration);
    }
}
```

2. Add a `ProjectReference` to the new Infrastructure project in
   `api/src/Wallow.Modules.Registry/Wallow.Modules.Registry.csproj`. In
   `api/src/Wallow.Api/Wallow.Api.csproj`, reference the module's Api and
   Infrastructure projects. Use the Inquiries entries as templates.

3. Add one entry to `WallowModuleRegistry.All` in
   `api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs`:

```csharp
public static IReadOnlyList<IWallowModule> All { get; } =
[
    new IdentityModule(),
    // …
    new {Module}Module(),
];
```

`Wallow.Api` filters the registry using `FeatureManagement:Modules.*`.
`Wallow.MigrationService` reads the full list.

> **Declare both assemblies in `HandlerAssemblies`, always** — even when one currently holds no
> handlers. An empty assembly costs nothing (Wolverine simply finds none), whereas omitting one means
> the first handler added there is silently never discovered. Anchor the Infrastructure entry on the
> module type itself so it cannot rot when the anchor type moves.

> **Note:** `IsCore` marks a module as a required platform dependency: it ignores its feature flag,
> is always registered, and migrates first. Identity is the only core module — set `IsCore => false`
> for anything you add.

4. The `.Api` assembly is named separately. `Wallow.Api` keeps a `_moduleApiAssemblies` table in
   `WallowModules.cs` mapping each module name to one of its own controller types, so that a disabled
   module's `ApplicationPart` can be removed and its routes disappear. The host
   checks the map against the registry at startup.

5. Update the module choices in both issue forms under `.github/ISSUE_TEMPLATE/`.
   Run `python3 scripts/ci/docs_check.py` with PyYAML installed to check the forms
   against the registry.

---

## Step 8: Add Feature Flag

Add the feature flag to `appsettings.json` under `FeatureManagement`:

```json
{
  "FeatureManagement": {
    "Modules.{Module}": true
  }
}
```

`WallowModules.IsModuleFlagEnabled` reads `FeatureManagement:Modules.{Name}` straight off
`IConfiguration` at startup — it does not go through `IFeatureManager`. The value must be a **scalar
boolean**: an absent key reads as disabled, and anything present that is not a scalar `true`/`false`
(a `EnabledFor`/`RequirementType` filter object, for instance) throws at startup rather than reading
as disabled. There is no request in flight for a `Microsoft.FeatureManagement` filter to evaluate
against, and a module that silently disabled itself would take its endpoints with it.

`IFeatureManager` is still registered (`services.AddFeatureManagement()`) and is still the supported
extension point for a fork's *own* feature flags — it is only Wallow's module gating that no longer
uses it.

---

## Step 9: Create Database Migration

```bash
dotnet ef migrations add InitialCreate \
    --project api/src/Modules/{Module}/Wallow.{Module}.Infrastructure \
    --startup-project api/src/Wallow.Api \
    --context {Module}DbContext
```

Nothing migrates the new schema on API startup, but **neither migration host needs a line for your
module**. Both derive the contexts they migrate from `DbContextTypes` and `SchemaName` on the
`IWallowModule` you wrote in Step 7:

1. **`Wallow.MigrationService`** applies migrations for every environment except `Testing`.
   `ModuleMigrations.AddModuleDbContexts` registers every context in every registry module against
   that module's own schema, and `ModuleMigrations.CreateRunners` builds the runners — core modules
   first and sequentially, feature modules in parallel. This host does **not** honour feature flags:
   it migrates every module's schema whether or not the API will register it, so a disabled module
   can be switched back on without a migration step.
2. **`RunTestMigrationsAsync`** in `api/src/Wallow.Api/WallowModules.cs` is the `Testing`-only
   in-process path. It takes the enabled module set as a parameter and migrates each module's
   `DbContextTypes` from it.

Only the auth-audit context (`AuthAuditDbContext`) is still registered by hand
in `api/src/Wallow.MigrationService/Program.cs`, because it belongs to no module.

---

## Step 10: Add Tests

Add `api/tests/Modules/{Module}/Wallow.{Module}.Tests/` to `api/Wallow.slnx`.
Follow the [testing guide](../development/testing.md#what-to-assert) to cover
the module's behavior, error responses, and tenant boundaries.

Add the lowercase shorthand to `resolve_filter()` and the help text in
`scripts/run-tests.sh`. Follow the `inquiries` branch. The script also accepts
an existing project path and exits with code 2 for an unknown target.

After restoring the solution, check the fast suites, module boundaries and
handler compilation. The last command requires Docker.

```bash
./scripts/run-tests.sh {module}
./scripts/run-tests.sh arch
./scripts/run-tests.sh api integration
```

---

## Step 11: Inter-Module Communication

### Publishing Integration Events

Define integration events in `api/src/Shared/Wallow.Shared.Contracts/{Module}/Events/`. Integration events use primitive types (not strongly-typed IDs) so consuming modules have no domain dependencies:

```csharp
// api/src/Shared/Wallow.Shared.Contracts/{Module}/Events/{Entity}CreatedEvent.cs
public sealed record {Entity}CreatedEvent : IntegrationEvent
{
    public required Guid {Entity}Id { get; init; }
    public required string Name { get; init; }
}
```

### Consuming Events from Other Modules

Create Wolverine handlers in your Application layer that reference events from `Shared.Contracts`:

```csharp
public static class SomeExternalEventHandler
{
    public static async Task HandleAsync(
        SomeExternalEvent evt,
        I{LocalService} service,
        CancellationToken cancellationToken)
    {
        await service.ProcessAsync(evt, cancellationToken);
    }
}
```

Keep project references between modules out of the build. For a result needed now,
depend on an interface from `Wallow.Shared.Contracts`, as Branding does for
`IStorageProvider`. Publish an [integration event](messaging.md#integration-events)
for independent reactions. Keep persistence private to its owning module.

---

## Shared Infrastructure

The following projects live under `api/src/Shared/` and use the `Wallow.` prefix.

| Capability | Location | Description |
|------------|----------|-------------|
| Auditing | `Shared.Infrastructure.Core/Auditing/` | Explicit authentication and account-lifecycle events recorded via `IAuthAuditService` |
| Caching | `Shared.Infrastructure.Core/Cache/` | Cache abstractions over Valkey (the `Redis` names in config keys and .NET APIs are Valkey's Redis-compatible protocol) |
| Messaging | `Shared.Infrastructure.Core/Messaging/` | Wolverine middleware and message conventions |
| Persistence | `Shared.Infrastructure.Core/Persistence/` | Shared EF Core conventions, interceptors, and migration helpers |
| Resilience | `Shared.Infrastructure.Core/Resilience/` | Shared retry and timeout policies |
| Background Jobs | `Shared.Kernel/BackgroundJobs/` (interface), `Shared.Infrastructure.BackgroundJobs/` (Hangfire implementation) | `IJobScheduler` abstraction over Hangfire |
| Plugins | `Shared.Infrastructure.Plugins/` | Isolated loading and lifecycle for plugin assemblies |
| AsyncAPI | `Shared.Infrastructure/AsyncApi/` | AsyncAPI document generation for the event catalog |
| Settings | `Shared.Infrastructure/Settings/` | Shared strongly-typed settings classes |
| API helpers | `Shared.Api/` | Shared controller extensions, settings, and health checks |

---

## Common Mistakes

| Mistake | Correct Approach |
|---------|------------------|
| Direct cross-module references | Use shared contracts for service calls or integration events |
| Api referencing its own Infrastructure | Api references Application and `Shared.Api`; DI wiring is in Infrastructure. Identity is the one existing exception — do not copy it |
| Module extensions in Api layer | Put `{Module}ModuleExtensions.cs` in `Infrastructure/Extensions/` |
| PascalCase column names | Always use `.HasColumnName("snake_case")` |
| Inline ID conversion | Use `StronglyTypedIdConverter<TId>()` |
| Hand-rolling tenant query filters | Extend `TenantAwareDbContext<TContext>` and call `ApplyTenantQueryFilters(modelBuilder)` |
| Migrating from module startup code | List the context in `IWallowModule.DbContextTypes`; both migration hosts read it from there |
| Missing TenantId index | Always index the `tenant_id` column |
| Publishing domain entities | Bridge only facts needed by other modules to integration events with portable payloads |
| Forgetting the registry | Add the module to `WallowModuleRegistry.All` — nothing else discovers it |
| Omitting an assembly from `HandlerAssemblies` | Always declare both `.Application` and `.Infrastructure`, even when one holds no handlers today |
| Missing design-time factory | Implement `IDesignTimeDbContextFactory<T>` so the EF tools can create this module’s context directly |
| Missing feature flag | Add `Modules.{Module}` to `appsettings.json` `FeatureManagement` |

---

## Pre-PR Checklist

- [ ] All 4 projects created with correct naming and added to solution
- [ ] Project references follow dependency rules
- [ ] Strongly-typed IDs implement `IStronglyTypedId<T>`
- [ ] Entities implement `ITenantScoped` (if tenant-scoped)
- [ ] Entities use factory methods, not public constructors
- [ ] Domain events raised in entity methods
- [ ] DbContext extends `TenantAwareDbContext<TContext>`, sets a lowercase schema, and calls `ApplyTenantQueryFilters`
- [ ] Entity configurations use `StronglyTypedIdConverter<T>` and snake_case columns
- [ ] [Enum storage](#enum-storage) is explicit and compatible with existing data
- [ ] TenantId column is indexed
- [ ] DomainEvents property is ignored in entity configurations
- [ ] Repository implements interface from Application layer
- [ ] New handlers follow the feature’s conventions and pass handler compilation tests
- [ ] [Handlers never call other handlers](messaging.md#handler-isolation). Shared operations live in application services.
- [ ] Every Infrastructure type a handler can inject is `public` — `ServiceLocationPolicy.NotAllowed` turns a non-public concrete type into a codegen failure on the first message
- [ ] Use `partial` for controllers hosting `[LoggerMessage]` or source-generated regex methods
- [ ] Logging goes through `[LoggerMessage]`, not interpolated logger calls
- [ ] Use explicit local types where available, as configured in `api/.editorconfig`
- [ ] `dotnet format` run over the solution
- [ ] Application extensions register validators
- [ ] Module extensions in Infrastructure layer
- [ ] `IWallowModule` implemented, declaring `Name`, `IsCore`, `HandlerAssemblies` (both assemblies), `DbContextTypes`, `SchemaName` and `AddServices`
- [ ] Module added to `WallowModuleRegistry.All`, and a row added to `_moduleApiAssemblies` in `WallowModules.cs`
- [ ] Feature flag added to `appsettings.json` as a scalar `true`/`false`
- [ ] Initial migration created (no migration-host registration needed — both hosts read `DbContextTypes`)
- [ ] `case` arm added to `resolve_filter()` in `scripts/run-tests.sh`
- [ ] Tests pass via `./scripts/run-tests.sh`
- [ ] No direct cross-module references

---

## Related Documentation

- [Messaging](messaging.md) — Wolverine, integration events, and `Shared.Contracts`
- [Authorization](authorization.md) — permissions and the `[HasPermission]` attribute
- [Background Jobs](background-jobs.md) — `IJobScheduler` and Hangfire
- [API Development](../development/api-development.md) — controller and endpoint conventions
- [Database Migrations](../development/database-migrations.md) — how migrations are applied
- [Identity architecture](../adr/0001-identity-behind-the-oidc-seam.md) — why Identity stays in process
