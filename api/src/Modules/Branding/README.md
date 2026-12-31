# Branding Module

## Overview

The Branding module manages per-client visual customization for OAuth/OIDC applications. Each client application (registered via OpenIddict) can have its own display name, tagline, logo, and theme colors. Branding data is tenant-scoped. Identity owns the separate organization-wide branding settings.

## Key Features

- **Client branding as an org sub-resource**: registration creates each application's branding row; the owning organization reads and replaces it and removes the logo under `…/organizations/{orgId}/clients/{clientId}/branding`
- **Logo management**: Upload/replace/delete logos through `IStorageProvider`, whose default provider is `Local` (see `Storage/README.md`); S3-compatible backends such as GarageHQ are opt-in. Magic-byte validation for PNG, JPEG, and WebP
- **Curated theme validation**: JSON theme restricted to `primary` and `primaryForeground` per `light`/`dark` mode, colors validated as oklch or hex
- **Caching**: The keyed `BrandingCache` holds up to 1,000 signed logo URLs for five minutes each. Reads never extend that lifetime.
- **Ownership enforcement**: the caller needs `OrganizationClientsManage`, access through the current tenant, global administration or a membership granting `CanManageClientsAsync`, and the client must be that organization's own application — resolved through `IOrganizationClientDirectory`, never OpenIddict
- **Reserved display name**: the end-user-facing display name may never case-insensitively equal the fork's app name (`ForkBrandingOptions`)
- **Multi-tenancy**: Automatic tenant isolation via EF Core query filters

## Architecture

Branding's [vertical slices](../../../../docs/architecture/overview.md) call module services
directly. Start with [GetBranding](Wallow.Branding/Features/GetBranding),
[UpsertBranding](Wallow.Branding/Features/UpsertBranding) or
[DeleteLogo](Wallow.Branding/Features/DeleteLogo). The partial controller root holds the
route and common ownership and image checks. The feature workflows own the write sequence.
[BrandingWrite](Wallow.Branding/Services/BrandingWrite.cs) evicts cached signatures and reconciles
uncertain commits using [LogoRemovalPolicy](Wallow.Branding/Domain/LogoRemovalPolicy.cs). [EventHandlers](Wallow.Branding/EventHandlers) receives
client lifecycle events. The public branding provider stays in Shared.Contracts for Identity.

**Database Schema**: `branding` (PostgreSQL), table `client_brandings`

## Domain

### ClientBranding (Entity)

The sole entity in this module. Stores branding configuration for an OAuth client application.

| Property | Type | Description |
|----------|------|-------------|
| `ClientId` | `string` | OpenIddict client identifier (unique index) |
| `DisplayName` | `string` | Required display name |
| `Tagline` | `string?` | Optional tagline |
| `LogoStorageKey` | `string?` | S3 object key for the logo |
| `ThemeJson` | `string?` | JSON theme (stored as `jsonb`) |
| `TenantId` | `TenantId` | Tenant scope |

### ClientBrandingId (Strongly-Typed ID)

`readonly record struct` implementing `IStronglyTypedId<ClientBrandingId>`.

## API Endpoints

There is no anonymous read by client id. The sign-in screens get branding through Identity's
transaction-scoped `GET /v1/identity/auth/authorize-context`, which reads this module's row via
the `IClientBrandingProvider` contract in `Shared.Contracts`. Each read checks the primary row,
so another server can replace or remove a logo without sharing a cache. Only a signature
for the same immutable key can be reused. Each signature lasts an hour. Synchronization
reads the current stored display name directly.

Management (org sub-resource): `/v1/identity/organizations/{orgId}/clients/{clientId}/branding`

| Method | Auth | Description |
|--------|------|-------------|
| `GET` | `OrganizationClientsManage` | The client's branding as its organization sees it |
| `PUT` | `OrganizationClientsManage` | Replace branding (multipart/form-data with optional logo) |
| `DELETE /logo` | `OrganizationClientsManage` | Remove the logo; the rest of the branding stays |

Logo uploads are validated for file type (magic bytes), size (max 2MB), and content type match.
A foreign organization, an unknown client and a service account are all answered 404.

## Integration Events

Consumed (Wolverine, in-memory):

| Event | Reaction |
|-------|----------|
| `ClientRegisteredEvent` | Creates the branding row for an application (display name defaults to the client name; a chosen initial branding wins) |
| `ClientDeletedEvent` | Removes the branding row and its logo |
| `OrganizationDeletedEvent` | Removes the deleted organization's branding rows and logos |

PUT trims names and taglines. Omitting the tagline or theme clears it. Omitting the
logo preserves it. PUT returns the submitted JSON formatting when it still represents
the saved theme. A differing concurrent theme wins. The update fact includes the owner,
client, actor, source IP and display name.

When Storage is disabled, reads return a null logo URL. Text and theme updates preserve
the stored key. Upload or removal of an existing logo returns 503 without changing the
row. Removing an absent logo still returns 204. Lifecycle deletion still removes rows and
logs any keys that need manual reconciliation when Storage returns.

Write workflows use `SaveChangesAndPublishAsync` to commit the change and outbox event
together, then invalidate the client's entry in `BrandingCache`. For a new row,
`UseTenant` sets the repository context to the owning organization before `Add`.

A replacement stages a unique object before saving. A PostgreSQL transaction advisory lock
serializes logo changes by client ID so the writer can identify the key it actually replaced.
Uploads and deletions run outside that lock. After commit, Branding evicts the cache entry
before deleting the displaced object. Deleting a logo clears the stored key first.

Logo keys use the registered application ID and the extension of the validated image format.
The name submitted by the browser does not determine any part of the storage path.

If the commit acknowledgement is lost, Branding waits for any pending logo transaction
and reads the current key from the primary database. If that check also fails, both objects
stay in storage. Unused keys get two bounded delete attempts. Persistent failures are logged
with the key for manual cleanup. Confirm the key is unreferenced before removal. Storage's
tenant file sweep deliberately excludes `client-logos/`.

Published:

| Event | Consumers |
|-------|-----------|
| `ClientBrandingUpdatedEvent` | Identity — writes the `ClientBrandingUpdated` audit row and syncs the OpenIddict application's display name by re-reading the current branding (the event is a trigger, not a payload) |

## Dependencies

| Project | Purpose |
|---------|---------|
| `Wallow.Shared.Kernel` | Base entities, strongly-typed IDs, multi-tenancy, Result pattern |
| `Wallow.Shared.Contracts` | `IStorageProvider` interface |
| `Wallow.Shared.Infrastructure.Core` | Cross-cutting infrastructure — tenant-aware persistence, caching, messaging ([README](../../Shared/Wallow.Shared.Infrastructure.Core/README.md)) |
| `Wallow.Shared.Contracts` (Identity) | Client ownership via `IOrganizationClientDirectory` — the module never touches OpenIddict or Identity's persistence |

## Configuration

Uses the shared `DefaultConnection` connection string. No additional configuration required. Its schema is migrated inline only in the `Testing` environment; everywhere else `Wallow.MigrationService` applies migrations.

## Testing

```bash
scripts/wallow-navigate.py http OrganizationClientBrandingUpsertBranding
scripts/wallow-navigate.py message ClientBrandingUpdatedEvent
./scripts/run-tests.sh branding all
```

`LogoWriteTests` exercises PostgreSQL with substituted storage and delivery.
`BrandingDeliveryTests` in the API integration suite uses PostgreSQL and the real
Wolverine outbox, interrupting only the post-commit dispatch. The two Identity
queues recover audit and display-name synchronization independently. Preserve
both receiver addresses through a rollback. Verify the committed key on the
primary before removing staged objects or replaying a write. See the
[messaging guide](../../../../docs/architecture/messaging.md) for receiver checks.

## EF Core Migrations

```bash
dotnet ef migrations add MigrationName \
    --project api/src/Modules/Branding/Wallow.Branding \
    --startup-project api/src/Wallow.Api \
    --context BrandingDbContext
```

## Related Documentation

- [Backend development and testing](../../../README.md)
- Integration event catalogue: [`Wallow.Shared.Contracts/README.md`](../../Shared/Wallow.Shared.Contracts/README.md)
