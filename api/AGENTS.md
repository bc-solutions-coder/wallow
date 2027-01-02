# Working on the .NET backend

Run commands from the repository root. [Backend setup](../docs/getting-started/developer-guide.md#getting-started) covers Aspire,
seeding and migrations. Build with `dotnet build api/Wallow.slnx` and format C# changes
with `dotnet format api/Wallow.slnx --exclude api/vendor/finbuckle/src`.

## Checks

- `./scripts/run-tests.sh` runs the fast suites. Use `./scripts/run-tests.sh arch` for
  [architecture checks](tests/Wallow.Architecture.Tests/), including module boundaries.
- Changes to handlers or dependency registration also need
  `./scripts/run-tests.sh api integration` for [handler compilation](tests/Wallow.Api.Tests/Integration/HandlerCodegenTests.cs).
  Integration tests require Docker. `./scripts/run-tests.sh all` runs both tiers.
- For Identity integration tests alone, use
  `./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`.
  The `identity` shorthand selects a different project.

## Implementation

- Start in `src/Modules/{Name}/Wallow.{Name}/Features/{Operation}/`. Identity groups
  operations by resource under `Features/{Resource}/{Operation}/`. Run
  `scripts/wallow-navigate.py http ScopesList` for a read or
  `scripts/wallow-navigate.py http ApiKeysCreateApiKey` for a write.
- Keep the partial action, operation-specific types and any handler and validator together.
  Follow the [architecture overview](../docs/architecture/overview.md) for vertical slices
  and A-Frame writes. Let the handler or service coordinate I/O and the domain decide.
  Use one service call for a direct read (`ScopesList`), a handler for a projection
  (`InquiriesGetSummaries`), a domain decision between load and save
  (`UpdateInquiryStatus`), or an independent receiver for a committed fact
  (`InquiryStatusChangedNotificationHandler`). A scoped feature workflow can own
  a credential or stream that should stay local. Keep effects out of domain decisions.
  Mirror the feature path in the test project. For existing multi-operation tests, check
  `tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json`.
  See the [module guide](../docs/architecture/module-creation.md) for registration and ownership.

- Follow [C# settings](.editorconfig) for explicit types. Use `ClaimsPrincipalExtensions`
  for claims and `[LoggerMessage]` for structured logging. Mark types partial when
  required by a source generator.
- Keep each module's persistence private. Share events, commands and service interfaces
  through module-owned contracts or [Shared.Contracts](src/Shared/Wallow.Shared.Contracts/).
  For new modules update
  both the [registry](src/Wallow.Modules.Registry/WallowModuleRegistry.cs) and the
  [host controller map](src/Wallow.Api/WallowModules.cs), including project references.
- Follow [handler isolation](../docs/architecture/messaging.md#handler-isolation).
  Share work through services. Never invoke another handler inline, including via helpers.
  Keep at most one EF context visible to a handler chain. Make infrastructure implementations
  of application and shared contracts public for Wolverine code generation.
- Use aggregate methods for state changes. Module contexts default to no tracking.
  Load tracked entities or attach them for mutations. Check existing EF mappings and
  migration snapshots before changing enum values or storage types.

Follow the [Identity decision](../docs/adr/0001-identity-behind-the-oidc-seam.md).
Clients use OIDC. Keep other modules out of Identity persistence. Use claims or a documented
contract for cross-module needs. Check actual token validation and revocation paths before
assuming a request is independent of Identity.
In XML comments, avoid consecutive hyphens. They make project files invalid XML.

## Module-specific behavior

- [Identity](src/Modules/Identity/README.md) uses services for organization clients.
  The directory maps `Tenant.Id` to a stable `TenantId`. A registered client and
  product admission must reference a product under that tenant. Tenant overrides
  depend on global-admin or operator claims, independently of client ID prefixes.
  API keys use Identity persistence. The unique hash lookup can run before tenant
  resolution. Only that lookup and the owner-wide quota count bypass tenant filters.
  Preserve tenant and owner checks when listing or revoking keys.
- [Branding](src/Modules/Branding/README.md) uses the event's client kind in the registration
  handler to avoid pulling Identity's context into the transaction. Set the owning tenant
  before adding a branding row. Preserve atomic publication and cache invalidation.
- [Inquiries](src/Modules/Inquiries/README.md) uses static command and event handlers
  alongside instance query handlers. Both shapes support Wolverine discovery.
- [Notifications](src/Modules/Notifications/README.md) saves in-app notifications before
  sending realtime updates. Push delivery and retries are independent per device.
- [Storage](src/Modules/Storage/README.md) has separate multipart and presigned paths.
  Check both key builders when changing object names. Preserve idempotent completion
  and account for pending and rejected files in quota checks.
