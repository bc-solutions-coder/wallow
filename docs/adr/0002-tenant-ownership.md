# ADR 0002. Bind the same owner in reads, writes and relationships

**Status** Accepted for the tenant foundation in [#441](https://github.com/bc-solutions-coder/wallow/issues/441).

## Decision

Map the existing owner UUID to Wallow's `TenantId` once. Keep this value object
in business code and use the same type as Finbuckle's tenant key in infrastructure.
A string identifier used to resolve a request never becomes a second database
column. Each module maps its own entities before applying the shared
[TenantOwnershipModel](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure.Core/Persistence/TenantOwnershipModel.cs).

- Use the named Finbuckle filter on each `ITenantScoped` entity. Additional
  filters such as soft deletion must have separate names. A context without
  a tenant cannot see tenant rows.
- Keep the owner as a concurrency token. EF includes the **original** owner in
  the SQL predicate for updates and deletes. Validate the original and current
  owner against the verified scope before saving. Query filters alone do not
  apply to attached changes. Direct SQL needs its own predicates.
- Keep the existing primary keys. Reference parents using the alternate key
  `(TenantId, Id)`. Product relationships must extend both sides in the same
  order to `(TenantId, ProductId, Id)`. Define unique indexes explicitly at
  the correct boundary. The physical Storage key remains globally unique.
  Bucket retention inherits its owner through table splitting.

## Verification

The `TenantRelationships` migrations pair comments with their inquiry and
files with their bucket. They preserve cascade and restrict deletion,
respectively. Existing mismatched links block the migration. Investigate
them before retrying. Never transfer ownership to make the migration pass.

At those two migration revisions on a disposable PostgreSQL database, run
[relationships.sql](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/tenancy/ef/relationships.sql)
with `psql`. It inserts valid pairs, verifies both foreign-key violations by
constraint name, and rolls back. The architecture tests check the finalized
model and generated SQL. Run the [isolation tests](../development/testing.md)
after changes to an owner, index or relationship.
