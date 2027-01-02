# Database development

Wallow uses EF Core and Npgsql against PostgreSQL. Each of the five modules
in the [registry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
owns a context and schema. The host owns a separate authentication audit
context. For the schema map, creation commands and production recovery see
[database migrations](database-migrations.md).

## Start with a real repository

Trace a change from the application interface to the infrastructure
implementation. For example, in Notifications look under
`api/src/Modules/Notifications/Wallow.Notifications/Persistence/`.

- `NotificationsDbContext.cs` selects the module schema, loads entity mappings
  and applies tenant query filters. Queries default to `NoTracking` here.
- `Configurations/NotificationConfiguration.cs` maps the entity, including
  its strongly typed ID and indexes. Check the generated migration and model
  snapshot when changing mappings.
- [NotificationRepository](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Persistence/Repositories/NotificationRepository.cs)
  uses that same scoped `NotificationsDbContext` for reads and writes.
  `GetByIdAsync` opts into `AsTracking()`. Paged reads filter, order and
  count before materializing a page. `MarkAllAsReadAsync` uses a set-based
  update that executes immediately and bypasses the change tracker.

For new queries, project only needed columns, use deterministic ordering for
pagination and inspect generated SQL and the query plan on representative
disposable data. Pass the caller's cancellation token through async operations.

## Read replicas

The modules register `IReadDbContext<TContext>` via
[AddReadDbContext](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure.Core/Extensions/ReadDbContextExtensions.cs).
The factory uses `ConnectionStrings:ReadReplicaConnection` when configured
and otherwise `DefaultConnection`. Module repositories currently do not
inject that wrapper. A no-tracking query on a primary context still runs
on the primary.

Before adopting the wrapper, verify tenant initialization on the newly
created context and test against a replica with lag. The separate factory
constructs its own context. Do not assume the primary scoped tenant binding
carries across. Keep authorization decisions and reads that must see a
just-committed write on the primary.

## API key storage

Identity stores API key hashes and metadata in PostgreSQL under
`identity.api_keys`. [ApiKeyRepository](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/Wallow.Identity/Repositories/ApiKeyRepository.cs)
uses `IdentityDbContext`. Authentication looks up the globally unique hash
before the caller's tenant is known. This lookup bypasses tenant query
filters to identify the owner. The quota check also bypasses the filter to count
active keys by `owner_id` across organizations. It returns only the count.
Keep listing and revocation scoped to the resolved tenant and user. Test valid, expired and
revoked keys and attempts to manage another tenant's keys.

## Tenant and transaction boundaries

`TenantAwareDbContext.ApplyTenantQueryFilters` binds normal EF queries on
`ITenantScoped` entities to the current context's tenant through the named Finbuckle filter.
The [ownership decision](../adr/0002-tenant-ownership.md) explains the typed
UUID, concurrency predicates and owner-qualified foreign keys. For pooled contexts,
register each business context with `AddTenantDatabase`. A rental receives its
owner from Finbuckle, including the product when applicable. Disposal clears
the previous binding. Read replicas use the same verified scope. Queries
without a tenant return no tenant rows.

Identity can open a context while authentication is still running. A
`TenantLease` captures the scoped verifier on checkout. The first verified
owner stays fixed for that rental. Both disposal paths clear the verifier
and owner. Read replicas use the same verifier and receive dependencies such
as Identity's data protection provider through DI.

Use a fresh context for directory operations that already verified an
explicit tenant, including setup and invitation processing. Each organization
seed entry resolves its settings writer in a separate scope. A failed write
must never change the owner of the caller's context. `TenantWriteGuard`
checks both current and original values before a save. The kernel has no
ambient owner or mutable tenant setter.

Use `IProductScoped` when a product is required or `ITenantOrProductScoped` when
a row can be tenant-wide. A missing product matches only tenant-wide rows in
the latter model. Both save APIs validate tenant and product IDs, including
the original values used by EF for concurrency checks. Direct SQL, bulk
writes and filter bypasses require a separate review and owner predicates.
Check the generated SQL and test with at least two owners.

A transaction opened on one context covers work enlisted in that transaction.
Other module contexts do not join it automatically. Keep a unit of work in the
owning module and use [messaging](../architecture/messaging.md) for
cross-module effects. Review retry and duplicate delivery behavior before
relying on an external side effect.

## Local development

Choose [Aspire or manual Compose](../getting-started/developer-guide.md#getting-started).
Use the connection supplied to that run. For standalone Compose, verify the
project and connect from the repository root with the container's configured
role and database.

```bash
docker compose --env-file docker/.env -f docker/docker-compose.yml exec postgres \
  sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
```

Confirm `SELECT current_database(), current_user, pg_is_in_recovery()`
before any change. See [infrastructure diagnostics](../operations/troubleshooting.md#1-infrastructure-issues)
for connection failures. Run relevant [integration and cross-tenant tests](testing.md)
against disposable PostgreSQL for changes to filters, schema or persistence.
