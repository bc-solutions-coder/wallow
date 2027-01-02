# Identity Module

## Overview

The [Branding module](../Branding/README.md) owns application themes and logos. Identity resolves registered clients for sign-in and consent.

The Identity module owns authentication, authorization, multi-tenancy, and user/organization management. Authentication is handled by **OpenIddict** (embedded OAuth 2.0 / OpenID Connect server) backed by **ASP.NET Core Identity** for user/role storage.

The module provides:

- OpenIddict OIDC server with authorization code flow (PKCE), client credentials, and refresh tokens
- ASP.NET Core Identity for user/role storage and password management
- Permission-based RBAC via role expansion
- Live tenant and product verification through Identity and Finbuckle 11
- Multi-tenancy support enabling tenant isolation across all modules
- Service account lifecycle management (OpenIddict client credentials)
- Developer app registration (OpenIddict authorization code applications)
- [API key creation, validation and revocation](#api-keys-v1identityauthkeys)

## Key Features

### Authentication
- **OpenIddict OIDC**: Authorization code flow (with PKCE), client credentials, and refresh tokens
- **Endpoints**: `/connect/authorize`, `/connect/token`, `/connect/logout`, `/connect/userinfo`
- **ASP.NET Core Identity**: `WallowUser` and `WallowRole` stored in the `identity` PostgreSQL schema
- **SignalR Support**: Query string token authentication for WebSocket connections

For a linked external login, the authenticated local account determines MFA even when
the provider changes or omits its email claim. Wallow sends enrolled users who need a
code to `/mfa/challenge`. When the organization requires enrollment and the grace period
has expired, Wallow sends users without a device to `/mfa/enroll`. Both routes use a
partial session until verification succeeds. Auth validates absolute return URLs against
the redirect allowlist for the requesting client before continuing.

### Authorization
- **Permission-Based RBAC**: Granular permissions across Users, Roles, Organizations, API Keys, and Admin
- **Role Expansion**: Roles expanded to permissions at request time via `PermissionExpansionMiddleware`
- **Three Role Tiers**: `admin` (all permissions), `manager` (subset), `user` (basic access)
- **RolePermissionLookup**: Single source of truth for role-to-permission expansion

### Multi-Tenancy
- Finbuckle resolves the signed `org_id` through the live Identity directory.
- The `X-Tenant-Id` hint must agree with the verified owner. A conflicting value returns 403.

### First-run setup

A new installation accepts `POST /v1/identity/setup/admin` with a new operator
email and the default tenant name in `organizationName`. The standalone
seeder calls [the same operation](Wallow.Identity/Services/BootstrapAdminService.cs)
for a configured `admin` block. The operation takes a PostgreSQL transaction lock
and records a single installation marker, a default tenant and a platform operator.
The operator receives no membership, role claim or product access. An email
already used by another account cannot receive operator access during setup.
A repeated or conflicting request returns HTTP 409. Running the seeder again
leaves the installation marker intact.

### Tenant and product directory

Every installation uses the same tenant and product model. The HTTP organization
routes address a tenant by its immutable UUID. Product IDs are independent UUIDs.
The [directory migration](Wallow.Identity/Migrations/20270102192038_ProductDirectory.cs)
requires a fresh installation and refuses a populated pre-release directory.
Recreate the disposable database and run migrations before provisioning accounts.

The [directory check](../../../../scripts/tenancy/ef/product-directory.sql) uses a
transaction that rolls back. From the repository root, point PostgreSQL's
connection variables at the migrated disposable database and run

```sh
psql -X -v ON_ERROR_STOP=1 -f scripts/tenancy/ef/product-directory.sql
```

The check requires rejection of missing or mismatched parents, duplicate slugs
and attempts to move registrations. It removes one membership and checks the
person and the other tenant's grants survive.

### Organization Clients
- **Self-service registration**: an organization admin or manager registers a confidential
  authorization-code application (`kind: application`) or a client-credentials service account
  (`kind: service-account`) on the org-scoped client surface (`OrganizationClientsController`
  / [OrganizationClientService](Wallow.Identity/Services/OrganizationClientService.cs)), gated by `OrganizationClientsManage`
- **Client ID derivation**: `app-<org-slug>-<name-slug>` / `sa-<org-slug>-<name-slug>`; name and
  id are immutable
- **Product binding** — Both kinds register under the tenant's default product on
  organization routes. The client registry supplies `org_id` and `product_id` for
  product-bound tokens. The two claims identify a scope. Access requires a grant.
- **Service accounts ignore every URI field** and can only use the `client_credentials` grant
- **Last-Used Tracking**: `ServiceAccountTrackingMiddleware` records `sa-`/`app-` client activity
  on the registered-client ledger
- **Registered-client ledger** — One `RegisteredClient` row per product client
  records tenant, product, kind, status, creator, creation time and last use.
  Register a new client to change parentage. Seed synchronization refuses reparenting.
- **Redirect URI rule**: absolute, fragment-free, HTTPS or loopback HTTP, enforced on the org
  surface, the admin surface, and seed sync (`ClientUriRules`)
- **Platform-only scopes**: `ApiScope.PlatformOnly` marks scopes an organization's application
  can never be granted

## Architecture

[Wallow.Identity](Wallow.Identity/Wallow.Identity.csproj) builds one runtime assembly.
Identity groups [vertical slices](../../../../docs/architecture/overview.md) by resource.
Start under `Wallow.Identity/Features/{Resource}/{Operation}/`. The `Wallow.Identity.Api`,
`.Application`, `.Domain` and `.Infrastructure` namespaces describe responsibilities
within that assembly.

### Find an operation

Run from the repository root.

```sh
scripts/wallow-navigate.py http ScopesList
scripts/wallow-navigate.py http ApiKeysCreateApiKey
```

- **Read scopes.** [ScopesController](Wallow.Identity/ScopesController.cs) owns the
  route. [List](Wallow.Identity/Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs)
  requires `ScopeRead`, calls [ApiScopeRepository.GetAllAsync](Wallow.Identity/Repositories/ApiScopeRepository.cs)
  through `IApiScopeRepository` and maps the rows to `ApiScopeDto`. The catalog is global.
  A nonblank category filters by exact match before ordering by category and code.
  The [controller tests](../../../tests/Modules/Identity/Wallow.Identity.Tests/Features/Scopes/GetApiScopes/ScopesControllerTests.cs)
  and [HTTP tests](../../../tests/Modules/Identity/Wallow.Identity.IntegrationTests/Scopes/ApiScopesTests.cs)
  check authorization, a single catalog query and public metadata.
- **Create an API key.** [CreateApiKey](Wallow.Identity/Features/ApiKeys/CreateApiKey/ApiKeysController.CreateApiKey.cs)
  checks the caller and organization, then passes claims and request values to
  [CreateApiKeyWorkflow](Wallow.Identity/Features/ApiKeys/CreateApiKey/CreateApiKeyWorkflow.cs).
  [ApiKeyCreationPolicy](Wallow.Identity/Features/ApiKeys/CreateApiKey/ApiKeyCreationPolicy.cs)
  checks scope names and permissions. The workflow verifies the service account's
  allowed scopes when applicable and calls [ApiKeyService](Wallow.Identity/Services/ApiKeyService.cs)
  to generate the credential.
  [ApiKeyRepository](Wallow.Identity/Repositories/ApiKeyRepository.cs) checks the
  owner quota and inserts the hash in one transaction. Check the
  [creation tests](../../../tests/Modules/Identity/Wallow.Identity.Tests/Features/ApiKeys/CreateApiKey/)
  and [key lifecycle](../../../tests/Modules/Identity/Wallow.Identity.IntegrationTests/ApiKeys/ApiKeyLifecycleTests.cs).

For a new operation, put the partial action, its inputs and any local handler together.
Keep shared HTTP types under `Http/`, value-only policies in the domain namespace
and state changes on domain entities. Mirror the resource and operation in the test project. See the
[module creation guide](../../../../docs/architecture/module-creation.md#add-a-feature).

### Registration

[WallowModuleRegistry](../../Wallow.Modules.Registry/WallowModuleRegistry.cs) lists
[IdentityModule](Wallow.Identity/IdentityModule.cs) first. Identity is required and
supplies one handler assembly, `IdentityDbContext` and the `identity` schema.
[AddIdentityModule](Wallow.Identity/Extensions/IdentityModuleExtensions.cs) registers
the Identity and API key error catalogs, application services and infrastructure.
[WallowModules](../../Wallow.Api/WallowModules.cs) identifies the controller assembly
through `UsersController`. See the [job aliases](../../../../docs/architecture/background-jobs.md#stored-job-names)
before moving any pruning job.

### Middleware Pipeline

[Program.cs](../../Wallow.Api/Program.cs) runs ASP.NET authentication before
[API key validation](Wallow.Identity/Authorization/ApiKeyAuthenticationMiddleware.cs).
A valid key establishes the principal and tenant. Mixed credentials return 401.
Tenant resolution and permission expansion run before policy authorization.
See [authentication](../../../../docs/architecture/authentication.md#api-keys).

## Domain Entities

- **WallowUser** - ASP.NET Core Identity user entity
- **WallowRole** - ASP.NET Core Identity role entity
- **Tenant** owns products, membership and tenant settings.
- **Product** has an immutable tenant parent and a unique slug within that tenant.
- **ProductAdmission** links one role to a product and a membership in the same tenant.
- **OrganizationSettings** - Per-organization policy and enrollment settings
- **Membership** - A user's membership in an organization, with lifecycle state
- **MembershipRole** - A role assigned within a membership
- **Invitation** - A pending invitation to join an organization
- **ActiveSession** - A tracked sign-in session
- **ApiScope** - System-defined OAuth2 scopes grantable to registered clients
- **RegisteredClient** links an application or service account to a single product and OpenIddict application.

## Integration Events Published

Identity publishes integration events via Wolverine covering user and client lifecycle,
passwordless, MFA, organization lifecycle, membership transitions, and invitations. The
**canonical catalogue is [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)**;
the records themselves live in `src/Shared/Wallow.Shared.Contracts/Identity/Events/`. This README
deliberately does not restate the list, because a partial copy here has drifted before.

## Integration Events Consumed

`OrganizationDeletedHandler` revokes the deleted tenant's API keys. It uses the
organization in the event, which may differ from the publisher's active tenant.

`ClientBrandingUpdatedHandler` reads the current display name from `IClientBrandingProvider`
and updates OpenIddict. Reading the latest value makes event redelivery safe.
`TelemetryProvisioningHandler` also handles client registration, client and organization
deletion, and changes to the desired telemetry configuration.

## API Endpoints

> [!NOTE]
> Routes are served at `/v1/...`. The `/api` prefix only exists when a reverse proxy adds
> it via the opt-in PathBase (`api/src/Wallow.Api/Program.cs`).

See `packages/sdk/openapi/v1.json` for SDK operations. For the protocol routes below,
open the [OpenIddict adapters](Wallow.Identity/OpenIddict/). The authenticated
[isolated organization helper](Wallow.Identity/TestSupportController.cs) is available
only in Development. [IdentityAdapterTests](../../../tests/Wallow.Architecture.Tests/Modules/IdentityAdapterTests.cs)
checks the verbs and routes of these exceptions to the feature layout.

### Auth (`/connect`)

| Method | Endpoint | Description |
|--------|----------|-------------|
| GET/POST | `/authorize` | OAuth 2.0 authorization endpoint |
| POST | `/token` | OAuth 2.0 token endpoint |
| GET/POST | `/logout` | End-session endpoint |
| GET/POST | `/userinfo` | OpenID Connect userinfo |

### Users (`/v1/identity/users`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | List users with search/pagination | UsersRead |
| GET | `/{id}` | Get user by ID | UsersRead |
| GET | `/me` | Get current user's profile | Authenticated |
| POST | `/` | Create new user | UsersCreate |
| POST | `/{id}/deactivate` | Deactivate user | UsersUpdate |
| POST | `/{id}/activate` | Activate user | UsersUpdate |
| POST | `/{userId}/roles` | Assign role to user | RolesUpdate |
| DELETE | `/{userId}/roles/{roleName}` | Remove role from user | RolesUpdate |

### Organizations (`/v1/identity/organizations`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| POST | `/` | Create organization | none — any signed-in account, org-less token included |
| GET | `/` | List organizations | OrganizationsRead |
| GET | `/{id}` | Get organization by ID | OrganizationsRead |
| DELETE | `/{id}` | Delete organization | OrganizationsDelete |
| POST | `/{id}/archive` | Archive organization | OrganizationsUpdate |
| POST | `/{id}/reactivate` | Reactivate organization | OrganizationsUpdate |
| POST | `/{id}/platform-suspension` | Place the platform's suspension on the organization, with a reason: every member's and bound client's tokens are revoked and every change to the organization is refused until it is lifted | Global admin |
| DELETE | `/{id}/platform-suspension` | Lift the organization's platform suspension; people sign in again, and clients the organization suspended itself stay suspended | Global admin |
| POST | `/{id}/leave` | Leave the organization | Authenticated |
| GET | `/{id}/members` | List organization members | OrganizationsRead |
| POST | `/{id}/members` | Add member | OrganizationsManageMembers |
| DELETE | `/{id}/members/{userId}` | Remove member | OrganizationsManageMembers |
| GET | `/{id}/members/pending` | List pending memberships | OrganizationsManageMembers |
| GET | `/{id}/members/suspended` | List suspended memberships | OrganizationsManageMembers |
| GET | `/{id}/members/denied` | List denied memberships | OrganizationsManageMembers |
| POST | `/{id}/members/{userId}/approve` | Approve a pending member | OrganizationsManageMembers |
| POST | `/{id}/members/{userId}/deny` | Deny a pending member | OrganizationsManageMembers |
| DELETE | `/{id}/members/{userId}/denial` | Clear a denial | OrganizationsManageMembers |
| POST | `/{id}/members/{userId}/suspend` | Suspend a member | OrganizationsManageMembers |
| POST | `/{id}/members/{userId}/reinstate` | Reinstate a member | OrganizationsManageMembers |
| PUT | `/{id}/enrollment` | Update enrollment policy | OrganizationsManageMembers |
| GET | `/{id}/settings` | Get organization settings | OrganizationsRead |
| PUT | `/{id}/settings` | Update organization settings | OrganizationsUpdate |

### Me (`/v1/identity/me`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/organizations` | Get current user's organizations | Authenticated |

### Roles (`/v1/identity/roles`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | List all roles | RolesRead |
| GET | `/{roleName}/permissions` | Get permissions for role | RolesRead |

### Clients (`/v1/identity/clients`)

`ClientsController` guards each action separately (the class level stays bare so the service-account
actions can carry their own permissions); every
row below — including the service-account actions — requires `AdminAccess`.

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | List OpenIddict applications | AdminAccess |
| GET | `/{id}` | Get application by client ID | AdminAccess |
| POST | `/` | Create application | AdminAccess |
| PUT | `/{id}` | Update application | AdminAccess |
| DELETE | `/{id}` | Delete application | AdminAccess |
| POST | `/{id}/rotate-secret` | Rotate client secret | AdminAccess |

### First-run setup

A new installation accepts `POST /v1/identity/setup/admin` with a new operator
email and the default tenant name in `organizationName`. The standalone
seeder calls [the same operation](Wallow.Identity/Services/BootstrapAdminService.cs)
for a configured `admin` block. The operation takes a PostgreSQL transaction lock
and records a single installation marker, a default tenant and a platform operator.
The operator receives no membership, role claim or product access. An email
already used by another account cannot receive operator access during setup.
A repeated or conflicting request returns HTTP 409. Running the seeder again
leaves the installation marker intact.

### Tenant and product directory

Every installation uses the same tenant and product model. The HTTP organization
routes address a tenant by its immutable UUID. Product IDs are independent UUIDs.
The [directory migration](Wallow.Identity/Migrations/20270102192038_ProductDirectory.cs)
requires a fresh installation and refuses a populated pre-release directory.
Recreate the disposable database and run migrations before provisioning accounts.

The [directory check](../../../../scripts/tenancy/ef/product-directory.sql) uses a
transaction that rolls back. From the repository root, point PostgreSQL's
connection variables at the migrated disposable database and run

```sh
psql -X -v ON_ERROR_STOP=1 -f scripts/tenancy/ef/product-directory.sql
```

The check requires rejection of missing or mismatched parents, duplicate slugs
and attempts to move registrations. It removes one membership and checks the
person and the other tenant's grants survive.

### Organization Clients (`/v1/identity/organizations/{orgId}/clients`)

Every action requires `OrganizationClientsManage` (built-in `admin` and `manager` roles) and
answers 404 to a caller who cannot address the organization — except the two platform-suspension
actions, which require a global admin and answer 403 to everyone else. While an organization is
platform-suspended, every non-read action here and on the organization itself answers 422 for
everyone but global admins.

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | List the organization's registered clients | OrganizationClientsManage |
| POST | `/` | Register an application or service account (returns secret, issuer, API base URL once) | OrganizationClientsManage |
| GET | `/{clientId}` | Get a registered client | OrganizationClientsManage |
| PATCH | `/{clientId}` | Update scopes, and for an application its redirect and logout URIs | OrganizationClientsManage |
| DELETE | `/{clientId}` | Delete a registered client: revokes its tokens, then removes the application, its consents and its branding | OrganizationClientsManage |
| POST | `/{clientId}/rotate-secret` | Rotate the secret (returned once); `revokeActiveTokens` also ends every token the client holds | OrganizationClientsManage |
| POST | `/{clientId}/suspend` | Suspend the client: every token is revoked and its realtime connections closed; authorize shows the auth host's error page and the token endpoint answers `invalid_client` until it is reinstated | OrganizationClientsManage |
| POST | `/{clientId}/reinstate` | Put a suspended client back in service; prior consents still stand | OrganizationClientsManage |
| POST | `/{clientId}/platform-suspension` | Place the platform's suspension on the client, with a reason the organization reads but cannot lift | Global admin |
| DELETE | `/{clientId}/platform-suspension` | Lift the client's platform suspension; the organization's own suspension, if any, still stands | Global admin |

Registration, rotation, suspension, reinstatement and deletion publish `ClientRegisteredEvent` /
`ClientSecretRotatedEvent` / `ClientSuspendedEvent` / `ClientReinstatedEvent` / `ClientDeletedEvent`,
which the auth-audit handler records with the actor, organization, client and caller IP; the Branding
module also listens for `ClientDeletedEvent` to drop the deleted client's branding and logo.
Rotate-with-revoke, suspension, deletion and organization-membership revocation all go through the one
`IAccessRevoker`. Platform suspension and its lift publish `ClientSuspendedByPlatformEvent` /
`ClientReinstatedByPlatformEvent` (and, on the organization, `OrganizationSuspendedByPlatformEvent` /
`OrganizationReinstatedByPlatformEvent`), which the auth-audit handler records with the operator and
— on the suspensions — the stated reason.

### Authorize Context (`/v1/identity/auth/authorize-context`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | The client behind a pending authorize transaction: branding, owning organization, first-party flag and scope descriptions. Takes the transaction's `returnUrl` (plus an optional `scope` override); the embedded `redirect_uri` must exactly match one the client registered, so nothing can be read by client id alone. Every failure is the same 404. | Anonymous (auth rate limit) |

### Service Accounts

Service accounts have no surface of their own: they are registered, listed, updated and deleted
on the Organization Clients routes above with `kind: service-account`. See
`docs/api/service-accounts.md`.

### API Keys (`/v1/identity/auth/keys`)

The [controller](Wallow.Identity/ApiKeysController.cs) defines the route. Its
[actions](Wallow.Identity/Features/ApiKeys/) require `ApiKeyManage`. POST creates a
key and returns the secret once. GET lists the current user's keys in the selected
tenant and DELETE `/{keyId}` revokes one.
Listings include expired keys and omit revoked keys. Requested scopes must be
allowed for the caller. The [per-user limit](../../../../docs/getting-started/configuration.md#api-keys)
counts active keys across the user's organizations. Creation takes a PostgreSQL
transaction lock on the owner before counting. Revoked keys and keys expiring
at or before the current time leave the quota. An exhausted quota returns 422
with `ApiKeys.LimitReached`.

One issuance uses the same key ID and hash across database retries. After a
lost commit acknowledgement, Identity checks for that key in its tenant before
retrying. The [HTTP and service tests](../../../tests/Wallow.Api.Tests/Integration/Identity/ApiKeyIssuanceTests.cs)
exercise simultaneous requests and interrupted commits. Drain old issuers or
pause key creation during rollout and rollback. Only resume when all issuers
enforce the owner lock.

[IdentityDbContext](Wallow.Identity/Persistence/IdentityDbContext.cs)
owns `identity.api_keys`. Identity migrations create the table. PostgreSQL stores
the credential hash, user ID, tenant, display prefix, scopes and usage metadata.
[Authentication](../../../../docs/architecture/authentication.md#api-keys) uses a
separate validation scope. The exact hash lookup and the per-owner quota count
bypass tenant filtering. Listing and revocation require the active tenant and owner.

Run `./scripts/run-tests.sh identity` for unit tests and
`./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`
with Docker for persistence, revocation and organization deletion coverage.

### API Scopes (`/v1/identity/scopes`)

| Method | Endpoint | Description | Permission |
|--------|----------|-------------|------------|
| GET | `/` | List available scopes | ScopeRead |

## Configuration

[Identity registration](Wallow.Identity/Extensions/IdentityInfrastructureExtensions.cs)
uses OpenIddict development certificates in Development and Testing. Other environments
load signing and encryption certificates from configured files. See [key rotation](../../../../docs/operations/key-rotation.md).
[ApiScopeSeeder](Wallow.Identity/Data/ApiScopeSeeder.cs) adds missing
scope codes. The [seeder worker](../../Wallow.SeederService/SeederWorker.cs) uses
`PreRegisteredClientSyncService` to synchronize configured clients.

## Dependencies

| Dependency | Purpose |
|------------|---------|
| `Wallow.Shared.Kernel` | `ITenantContext`, `TenantId`, base entity types |
| `Wallow.Shared.Contracts` | Cross-module service interfaces and integration events |
| `Wallow.Shared.Infrastructure` | `IWallowModule` and shared registration support |
| `Wallow.Shared.Api` | HTTP problem responses and shared API helpers |

## Adding a New Permission

[PermissionType](../../Shared/Wallow.Shared.Kernel/Identity/Authorization/PermissionType.cs)
defines permissions as public string constants.

1. Add a `public const string` to `PermissionType` (Kernel)
2. Map it to the roles that should carry it in `RolePermissionMapping` (Kernel).
   [RolePermissionLookup](Wallow.Identity/Authorization/RolePermissionLookup.cs) delegates to that mapping.
3. If scope-based, add the mapping to `ScopePermissionMapper` (Kernel).
   `PermissionExpansionMiddleware` only calls it
4. Apply `[HasPermission(PermissionType.NewPermission)]` to controller actions

## Testing

```bash
./scripts/run-tests.sh identity      # Wallow.Identity.Tests (fast tier)

# `integration` selects Category=Integration solution-wide, not just this module. To run only this
# module's integration suite, pass its path plus the tier -- the tier is required, because the
# default filter excludes Category=Integration and a zero-test run is now a failure.
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration
```

## EF Core Migrations

From the repository root, restore the local tools and check the model before scaffolding.
The [design-time factory](Wallow.Identity/Persistence/IdentityDbContextFactory.cs) targets
localhost and uses `WALLOW_DB_PASSWORD`. Keep the existing
[migrations](Wallow.Identity/Migrations/), snapshot and `identity."__EFMigrationsHistory"`.

```bash
dotnet tool restore
dotnet ef migrations has-pending-model-changes \
    --project api/src/Modules/Identity/Wallow.Identity \
    --startup-project api/src/Wallow.Api \
    --context IdentityDbContext
```

Only scaffold after an intentional model change. Replace `MigrationName` with a
descriptive name and follow the [migration review steps](../../../../docs/development/database-migrations.md#creating-migrations).

```bash
dotnet ef migrations add MigrationName \
    --project api/src/Modules/Identity/Wallow.Identity \
    --startup-project api/src/Wallow.Api \
    --context IdentityDbContext \
    --output-dir Migrations \
    --namespace Wallow.Identity.Infrastructure.Migrations
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)

### Management directory

The confidential `management` client uses its own callback on port 3004 in
development. Configure the redirect and logout URIs and supply the client
secret through deployment configuration. A management token has audience
`wallow-management` and carries no organization or product selection.

Start with `GET /v1/identity/management/tenants`. The API checks the active
account and current assignments before listing or changing tenants and their
products. Creating a tenant requires a platform operator. A tenant administrator
can manage that tenant's products. A product administrator can edit the assigned
product. For temporary support, record a reason and expiry under the product's
`support` endpoint and obtain separate approval. These administrative actions
do not grant a session for reading business data.

### Membership and enrollment

Tenant membership and product roles are separate assignments. Start with
invitation-only enrollment. The invitation service verifies the current
issuer, recipient and product before accepting an invitation. A tenant admin
can grant product administration. A product admin can delegate customer
access to an existing member.

Use the management directory to review members, pending invitations and
requests for approval. A product can admit existing members, accept requests
for review or permit public enrollment. Removing a membership ends the
associated product access while preserving the person's other memberships.
