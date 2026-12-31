# Database migrations

## Contexts and history

Each context writes `"__EFMigrationsHistory"` in its own PostgreSQL schema.
The [module registry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
lists five modules. The [migration host](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.MigrationService/Program.cs)
adds the host-owned audit context separately.

| Owner | Context | Schema | Migration phase |
| --- | --- | --- | --- |
| Identity, including API keys | `IdentityDbContext` | `identity` | Core |
| Host authentication audit | `AuthAuditDbContext` | `auth_audit` | After Identity |
| Branding | `BrandingDbContext` | `branding` | Parallel features |
| Notifications | `NotificationsDbContext` | `notifications` | Parallel features |
| Storage | `StorageDbContext` | `storage` | Parallel features |
| Inquiries | `InquiriesDbContext` | `inquiries` | Parallel features |

The `AddIdentityApiKeys` migration creates an empty `identity.api_keys`
table for [API key storage and validation](database-development.md#api-key-storage).
It does not import existing credentials. If an installation has prior keys,
review credential continuity before upgrading.

[ModuleMigrations](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.MigrationService/ModuleMigrations.cs)
registers each module's `DbContextTypes` with its declared `SchemaName`.
The worker uses `ConnectionStrings:DefaultConnection` and migrates the entire
shipped registry, including optional features disabled in the API. The
[worker](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.MigrationService/MigrationWorker.cs)
runs the core list sequentially, then starts the feature runners together.
A nonzero exit can leave some contexts already migrated.

## Where migrations run

| Environment | Runner |
| --- | --- |
| Aspire | AppHost starts `wallow-migrations` before seeding and API startup. |
| Standalone development | The API alone does not migrate. Use the [manual Compose sequence](../getting-started/developer-guide.md#manual-compose) with a disposable target. |
| API `Testing` environment | `RunTestMigrationsAsync` in [WallowModules](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/WallowModules.cs) migrates enabled modules and the audit context inline. |
| E2E and production Compose | `wallow-migrations` must complete successfully before the seeder runs. |

The [migration project](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.MigrationService/Wallow.MigrationService.csproj)
uses the .NET 11 ASP.NET base image and repository `wallow-migrations`.
Use the matching image set from [CI and publication](../operations/ci-publication.md).
Production execution belongs to the [deployment workflow](../operations/deployment.md).

## Creating migrations

1. Change the model and entity mappings in the owning module. Check that
   the model's default schema, module registration, infrastructure registration
   and design-time factory all agree. For a new module, follow
   [module creation](../architecture/module-creation.md).
2. From the repository root restore the .NET tools. Choose the module project
   and context explicitly. For example, **only after making a corresponding
   Inquiries model change**, scaffold a named migration.

   ```bash
   dotnet tool restore
   dotnet ef migrations add AddSubmissionStatusField \
     --project api/src/Modules/Inquiries/Wallow.Inquiries \
     --startup-project api/src/Wallow.Api \
     --context InquiriesDbContext
   ```

   `InquiriesDbContextFactory` uses localhost and `WALLOW_DB_PASSWORD` for
   design time. Check the factory for the chosen context before using any
   database-connected tooling. Runtime worker configuration is separate.
3. Review `Up`, `Down`, designer metadata and the model snapshot together.
   Inspect SQL for dropped data, locks, backfills and dependencies across
   parallel features. Handle existing rows and upgrades explicitly. Test
   both a clean start and an upgrade from the prior schema with representative
   records. Verify tenant ownership, counts and application reads after migration.
4. Commit the migration and snapshot with the model change. Keep migrations
   already applied to shared environments intact. Introduce corrections as
   reviewed forward migrations.

### Identity model check

Identity and API keys share `IdentityDbContext`. The runtime project contains the
existing migrations and snapshot. Moving files into that project requires no new
migration. After `dotnet tool restore`, compare the model with the snapshot.

```bash
dotnet ef migrations has-pending-model-changes \
  --project api/src/Modules/Identity/Wallow.Identity \
  --startup-project api/src/Wallow.Api \
  --context IdentityDbContext
```

For a model change, follow the [Identity migration command](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/README.md#ef-core-migrations)
to keep files in `Migrations/` and preserve the `Wallow.Identity.Infrastructure.Migrations`
namespace. The [factory](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/Wallow.Identity/Persistence/IdentityDbContextFactory.cs)
uses localhost and `WALLOW_DB_PASSWORD`. Verify that an upgrade preserves existing
rows in `identity.api_keys` and the applied IDs in `identity."__EFMigrationsHistory"`.

## Investigate a failed migration

Pause retries and writes. Verify the Docker endpoint or database host, project,
database, role, intended version and primary server. Preserve sanitized logs
and a [verified backup](../operations/deployment.md#confirm-the-target-and-take-a-backup)
before repair. Use a read-only connection for inspection.

```sql
SELECT current_database(), current_user, pg_is_in_recovery();
SELECT table_schema, table_name
FROM information_schema.tables
WHERE table_name = '__EFMigrationsHistory'
ORDER BY table_schema;
```

For each relevant history table **confirmed to exist**, inspect the recorded
IDs. For example, for Identity run the following query.

```sql
SELECT "MigrationId", "ProductVersion"
FROM identity."__EFMigrationsHistory"
ORDER BY "MigrationId";
```

- **Table already exists or missing history.** Compare migration IDs from
  the deployed version with actual tables, columns, constraints, indexes and
  data in each affected schema. Verify the schema selected by the factory
  and the worker. A missing history row alone cannot establish whether a
  change ran. Avoid edits to history, schema drops or replaying all migrations
  against a shared database.
- **Context missing.** Check the selected project, design-time factory,
  `IWallowModule.DbContextTypes` and `WallowModuleRegistry.All`. Inspect
  the host registration separately for `AuthAuditDbContext`.
- **Partial upgrade.** Reproduce the failure on an isolated restore.
  Reconcile the schema and data with a reviewed repair or restore a coherent
  snapshot. Retry the pinned target only when the remaining migrations are
  safe. Verify all histories, the worker and seeder exit codes and API
  readiness. An [image rollback](../operations/deployment.md#updates-and-recovery)
  requires compatibility with the resulting database.
