# Module creation guide

Start with one business operation. In [Vertical Slice Architecture](overview.md), a
new action on an existing aggregate belongs beside its siblings in the same module.
Create a module when the capability owns rules and data that other modules should
access only through a public contract.

## Add a feature

1. Find a similar endpoint with `scripts/wallow-navigate.py http inquiriesSubmitMutation`
   or search for its action. Read its controller root for the route, permissions and common response mapping.
2. Create `api/src/Modules/{Name}/Wallow.{Name}/Features/{Operation}/`. For Identity,
   include the resource as in `Features/ApiKeys/CreateApiKey/`. Keep the action,
   operation-specific inputs, outputs and any validator in this folder. If you dispatch
   a local command or query, keep it here with its one handler. Actions can call a
   module service directly.
3. Extend the partial controller in a file named `{Controller}.{Operation}.cs`. Preserve the route,
   action name, version and response metadata when moving an operation. Keep HTTP types out of
   the domain and keep EF calls out of the controller.
4. Mirror the feature path in `api/tests/Modules/{Name}/Wallow.{Name}.Tests/Features/`.
   If an existing scenario covers several operations, link the action to its executable
   test in `api/tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json`. Include
   a denial case and a second tenant for private data. Use PostgreSQL for translation,
   rollback and concurrency assertions.
5. Run the module suite and the [pre-PR checklist](#pre-pr-checklist). If an operation changes
   the HTTP contract, follow the [API development guide](../development/api-development.md).

### Choose the owner

Find the code that decides the outcome before introducing a request or handler. A vertical slice
groups the HTTP action with the operation it exposes. Use A-Frame for decisions with effects.
Load the facts in a feature-local workflow or handler, apply a domain rule to values, then commit
the change and its required outgoing work. Keep claims, streams and HTTP responses at the edge.
Test the decision without a database and the effect through the real persistence boundary.

Paths below start in `api/src/Modules/{Name}/Wallow.{Name}/` and the matching
`api/tests/Modules/{Name}/Wallow.{Name}.Tests/`.

| Behavior | Start here | Check the behavior |
| --- | --- | --- |
| Existing service owns a read | Identity · `Features/Users/GetUsers/UsersController.GetUsers.cs` calls `SearchUsersAsync` | `Features/Users/GetUsers/UsersControllerTests.GetUsers.cs` |
| Read needs its own projection | Inquiries · `Features/GetInquiries/GetInquiriesHandler.cs` | `Features/GetInquiries/GetInquiriesHandlerTests.cs` |
| Write decides a state transition | Inquiries · `Features/UpdateInquiryStatus/UpdateInquiryStatusHandler.cs` | `Features/UpdateInquiryStatus/UpdateInquiryStatusAllTransitionsTests.cs` |
| Independent reaction to a committed fact | Notifications · `EventHandlers/InquiryStatusChangedNotificationHandler.cs` | `EventHandlers/InquiryStatusChangedNotificationHandlerTests.cs` |

Keep a direct read when one call already owns the operation. For a write, keep reusable invariants
on the aggregate. Put a rule specific to one operation beside its action under the
`Wallow.{Name}.Domain.Policies.{Operation}` namespace. Pass the rule values, including the
current time when it matters. Keep EF, HTTP, provider calls and messaging in the workflow.
A command with pipeline behavior belongs to a single Wolverine handler. For a local workflow
that owns a stream or secret, register a scoped class and call its `ExecuteAsync` directly.

Reuse an existing request when it describes the same operation. For example, notification type
settings use `SetChannelEnabledCommand`. Keep the shared `UploadFileCommand` contract at its
existing address. Signed Storage streams stay outside the SDK and validate their signature,
expiry and path at the HTTP boundary. OpenIddict owns protocol exchanges. Test those routes
directly. Never add a forwarding handler to satisfy a folder convention.

### Read example

Open `api/src/Modules/Inquiries/Wallow.Inquiries/Features/GetInquiries/`.
The action parses a status, dispatches a query and maps the result for HTTP. The handler filters
the module context, orders and projects in SQL. Use an untracked read. Check visibility before
projecting a private field. A list endpoint and a detail endpoint can share a projection in
`Models/`. Avoid a repository that just delegates to EF.

### Write example

Open `Features/UpdateInquiryStatus/` in the same project for an
[A-Frame Architecture example](overview.md#how-does-a-write-work). The validator checks the input.
The handler loads tracked state through the tenant filter. The aggregate in
`Domain/Entities/Inquiry.cs` owns the valid transitions. The mapper preserves the ID and
timestamp of the resulting fact. The writer commits the state change and the outgoing
message together. See [messaging](messaging.md#end-to-end-example) for the two transaction paths.

For a service-based example, see `Wallow.Branding/Features/UpsertBranding/`. Reuse the client
directory and the branding service for ownership, caching and storage. Keep inbound event
handlers in `EventHandlers/` and provider adapters in the owning runtime. A handler cannot
dispatch another handler, even through a helper.

### Identity examples

From the repository root, trace a read and a write. Both commands show the C# action
and test locations.

```sh
scripts/wallow-navigate.py http ScopesList
scripts/wallow-navigate.py http ApiKeysCreateApiKey
```

1. Start at `api/src/Modules/Identity/Wallow.Identity/`. Read `ScopesController.cs`
   for the route, then `Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs`.
   The action is named `List` and calls `IApiScopeRepository.GetAllAsync` directly.
   The catalog has no second message entry point. Check omitted, empty and unknown categories.
2. Open `ApiKeysController.cs`, then `Features/ApiKeys/CreateApiKey/`. The action binds
   the caller. The scoped `CreateApiKeyWorkflow` checks permitted scopes and calls
   `IApiKeyService`. The repository checks the owner’s quota inside the issuing
   transaction. Follow the binding in `Extensions/IdentityInfrastructureExtensions.cs` to
   `Services/ApiKeyService.cs`. Check tenant isolation and revocation in
   [ApiKeyLifecycleTests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Modules/Identity/Wallow.Identity.IntegrationTests/ApiKeys/ApiKeyLifecycleTests.cs).

Keep protocol exchanges in `OpenIddict/` and the Development-only helper in
`TestSupportController.cs`. [IdentityAdapterTests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/Modules/IdentityAdapterTests.cs)
lists the exceptions to the feature convention. Check those endpoints over HTTP
separately from the SDK snapshot.

## Create a module

Use the smallest runtime that has the same responsibilities as the proposed module.
Inquiries demonstrates EF reads and writes. Branding demonstrates shared orchestration.
Keep the stable namespaces when moving existing types. Wolverine message identities, persisted
jobs and generated clients can depend on them.

```text
api/src/Modules/Orders/
  README.md
  Wallow.Orders/
    Wallow.Orders.csproj
    OrdersModule.cs
    OrdersController.cs
    Features/
      GetOrder/
        OrdersController.GetOrder.cs
        GetOrderQuery.cs
        GetOrderHandler.cs
    Domain/
    Persistence/
    Migrations/
    Registration/
  Wallow.Orders.Contracts/        only for types another module needs
api/tests/Modules/Orders/Wallow.Orders.Tests/
  Features/GetOrder/
```

1. Add the runtime and tests to `api/Wallow.slnx`. Follow the framework, analyzer and central
   package settings in `api/`. Use the Inquiries project references as an example and keep
   only dependencies you need. Reference a sibling's public contracts or shared libraries.
   Never reference another runtime. Architecture tests discover the shipped modules from the registry.
2. Keep identifiers, invariants and local facts under the module's `Domain` namespace.
   Retain `.Api.Controllers` for actions, `.Application.Commands` and `.Application.Queries`
   for messages and handlers, and `.Infrastructure.Persistence` for the context. Namespace
   rules still apply inside a single assembly. Public methods needed for Wolverine code
   generation remain public. Cross-module access requires a contract.
3. Register validators once with `AddValidatorsFromAssembly`. Follow the pooled context,
   `AddTenantDatabase`, schema and history setup in `Wallow.Inquiries/Registration/`.
   Match the model's default schema, design-time factory and the module's `SchemaName`.
   Review the generated SQL and migration snapshot. Apply migrations with Wallow.MigrationService.
   See [database migrations](../development/database-migrations.md).
4. Implement `IWallowModule`. Set `Name`, `IsCore`, `SchemaName` and `DbContextTypes`.
   Return `[typeof(OrdersModule).Assembly]` from `HandlerAssemblies` and register scoped
   dependencies in `AddServices`. A contracts project supplies records and has no handlers.
5. Add project references and an entry to `api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs`
   and the controller map in `api/src/Wallow.Api/WallowModules.cs`. Configure the optional
   flag `FeatureManagement:Modules.Orders` as appropriate. Test with the module enabled and
   disabled. The migration worker uses the registry independently of HTTP routing.
6. Reference the runtime in the architecture and module tests. Check project coverage,
   module isolation, domain boundaries, handler discovery, schema and endpoint coverage.
   Include one integration test that exercises the public action and a separate contract
   test for each externally consumed event.
7. Document the three most useful entry points, persistence, flags and integration contracts
   in the module README. Include one command that verifies the public path.

## Pre-PR checklist

Run from the repository root. Replace `inquiries` with the affected module or pass its test
project path. Docker is required for the integration tier. For Identity use
`./scripts/run-tests.sh identity` for unit tests and
`./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`
for the separate integration project.

```sh
dotnet restore api/Wallow.slnx
dotnet build api/Wallow.slnx --no-restore
./scripts/run-tests.sh arch
./scripts/run-tests.sh inquiries
./scripts/run-tests.sh inquiries integration
./scripts/run-tests.sh api integration
scripts/wallow-navigate.py check
pnpm check:generated
```

- Verify that migration history and existing rows survive an upgrade and a rerun.
- Compare the live OpenAPI document with the SDK snapshot. The generated-code check
  compares TypeScript with the committed snapshot only.
- Verify tenant boundaries and operation IDs. For durable work, exercise enqueue failure,
  redelivery and replay against an existing row. Check owners and consumers in the development
  AsyncAPI documents. Preserve queued job names through the rollback window.
- Run the [testing guide](../development/testing.md) checks for affected clients and the
  [database guide](../development/database-migrations.md) checks for schema changes.
