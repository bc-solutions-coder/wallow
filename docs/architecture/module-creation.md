# Module creation guide

Start with the business operation. A new action on an existing aggregate belongs beside its
siblings. Create a module when the capability owns rules and data that other modules should
access only through a public contract. Wallow runs these modules in one API process.

## Add a feature

1. Find a similar endpoint with `scripts/wallow-navigate.py http inquiriesSubmitMutation`
   or search for its action. Read its controller root for the route, permissions and common response mapping.
2. Create `api/src/Modules/{Name}/Wallow.{Name}/Features/{Operation}/`. Use one folder for the
   HTTP action, operation-specific request and response types, local message, handler and any validator.
   An action calling a shared service directly can omit the message and handler.
3. Extend the partial controller in a file named `{Controller}.{Operation}.cs`. Preserve the route,
   action name, version and response metadata when moving an operation. Keep HTTP types out of
   the domain and keep EF calls out of the controller.
4. Start with the matching tests in `api/tests/Modules/{Name}/Wallow.{Name}.Tests/Features/`.
   Include a denial case and a second tenant for operations touching private data. Use PostgreSQL
   for translation, rollback and concurrency assertions.
5. Run the module suite and the [pre-PR checklist](#pre-pr-checklist). If an operation changes
   the HTTP contract, follow the [API development guide](../development/api-development.md).

### Read example

Open `api/src/Modules/Inquiries/Wallow.Inquiries/Features/GetInquiries/`.
The action parses a status, dispatches a query and maps the result for HTTP. The handler filters
the module context, orders and projects in SQL. Use an untracked read. Check visibility before
projecting a private field. A list endpoint and a detail endpoint can share a projection in
`Models/`. Avoid a repository that just delegates to EF.

### Write example

Open `Features/UpdateInquiryStatus/` in the same project. The validator checks the input.
The handler loads tracked state through the tenant filter. The aggregate in
`Domain/Entities/Inquiry.cs` owns the valid transitions. The mapper preserves the ID and
timestamp of the resulting fact. The writer commits the state change and the outgoing
message together. See [messaging](messaging.md#end-to-end-example) for the two transaction paths.

For a service-based example, see `Wallow.Branding/Features/UpsertBranding/`. Reuse the client
directory and the branding service for ownership, caching and storage. Keep inbound event
handlers in `EventHandlers/` and provider adapters in the owning runtime. A handler cannot
dispatch another handler, even through a helper.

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
   Never reference another runtime. The existing Identity and ApiKeys projects use the four-layer
   layout. Architecture tests discover both layouts from the registry.
2. Keep identifiers, invariants and local facts under the module's `Domain` namespace.
   Retain `.Api.Controllers` for actions, `.Application.Commands` and `.Application.Queries`
   for messages and handlers, and `.Infrastructure.Persistence` for the context. Namespace
   rules still apply inside a single assembly. Public methods needed for Wolverine code
   generation remain public. Cross-module access requires a contract.
3. Register validators once with `AddValidatorsFromAssembly`. Follow the scoped context,
   tenant interceptor, schema and history setup in `Wallow.Inquiries/Registration/`.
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
project path. Docker is required for the integration tier.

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
