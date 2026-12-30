# Shared Libraries

## Overview

Foundational libraries providing the building blocks for all Wallow modules. Each project's own
README is the authoritative description; this page is an index, not a second copy.

| Project | What it is |
|---------|------------|
| [`Wallow.Shared.Kernel`](Wallow.Shared.Kernel/README.md) | DDD primitives, multi-tenancy, `Result<T>`, custom fields, JWT claim helpers |
| [`Wallow.Shared.Contracts`](Wallow.Shared.Contracts/README.md) | Shared integration events and service interfaces |
| [`Wallow.Shared.Infrastructure`](Wallow.Shared.Infrastructure/README.md) | Settings framework and module coordination |
| [`Wallow.Shared.Infrastructure.Core`](Wallow.Shared.Infrastructure.Core/README.md) | Core middleware, caching, messaging, auditing, persistence |
| [`Wallow.Shared.Infrastructure.BackgroundJobs`](Wallow.Shared.Infrastructure.BackgroundJobs/README.md) | Hangfire job scheduling integration |
| [`Wallow.Shared.Infrastructure.Plugins`](Wallow.Shared.Infrastructure.Plugins/README.md) | Plugin system: discovery, isolated loading, lifecycle |
| [`Wallow.Shared.Api`](Wallow.Shared.Api/README.md) | Shared API utilities |

Module registration is assembled in `Wallow.Api/WallowModules.cs`.

## Dependency rules

Keep persistence and implementation references within a module. Use a module-owned contract
project such as [Inquiries contracts](../Modules/Inquiries/Wallow.Inquiries.Contracts/)
for events consumed by other modules. Keep common types and existing shared APIs
in [Shared.Contracts](Wallow.Shared.Contracts/README.md).
Review [the architecture tests](../../tests/Wallow.Architecture.Tests/) for enforced
boundaries and the [module guide](../../../docs/architecture/module-creation.md)
for layout conventions and examples.
