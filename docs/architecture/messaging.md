# Messaging

This guide covers how Wallow's modules talk to each other. Everything runs on **Wolverine**, used as
a single unified CQRS mediator and message bus inside one process — there is no external broker.

## Overview

Wallow is a modular monolith. Modules (Identity, Storage, Notifications, Inquiries,
ApiKeys, Branding) never reference each other's projects. The only cross-module coupling allowed is a
project reference to `Wallow.Shared.Contracts`. That assembly is the public boundary between modules
and holds three kinds of thing: the integration event records, the cross-module service and query
interfaces (`IUserService`, `IApiKeyService`, `IStorageProvider`, `ISseDispatcher`, and others), and
the supporting value types those signatures need. It also holds exactly one command —
`Storage/Commands/UploadFileCommand.cs` — because Storage's upload is invoked from another module.
That is the exception, not the pattern: a command normally stays inside its own module.

Three kinds of message travel over the bus:

| Kind | How it is sent | Scope |
|------|----------------|-------|
| Commands and queries | `IMessageBus.InvokeAsync(...)` — runs the handler inline and returns its result | Within one module, except `UploadFileCommand` |
| Integration events | `IMessageBus.PublishAsync(...)` — fans out to every discovered handler | Across modules |
| Domain events | `AggregateRoot.RaiseDomainEvent(...)` collects them on the aggregate | Within one module |

Domain events (`IDomainEvent`, `api/src/Shared/Wallow.Shared.Kernel/Domain/IDomainEvent.cs`) are an
internal implementation detail of a module. Integration events (`IIntegrationEvent`,
`api/src/Shared/Wallow.Shared.Contracts/IIntegrationEvent.cs`) are the published contract — once
another module handles one, changing its shape is a breaking change.

## Integration Events

An integration event is an immutable record in `api/src/Shared/Wallow.Shared.Contracts/` that inherits
the `IntegrationEvent` base record, which supplies `EventId` (`Guid`) and `OccurredAt` (`DateTime`).

```csharp
namespace Wallow.Shared.Contracts.Identity.Events;

/// <summary>
/// Published when a user requests email verification.
/// </summary>
public sealed record EmailVerificationRequestedEvent : IntegrationEvent
{
    public required Guid UserId { get; init; }
    public Guid? TenantId { get; init; }
    public required string Email { get; init; }
    public required string FirstName { get; init; }
    public required string VerifyUrl { get; init; }
}
```

Authoring rules, taken from the conventions the existing events already follow:

- **Namespace** — `Wallow.Shared.Contracts.{Module}.Events`, one file per event. The namespace is what
  the AsyncAPI generator uses to attribute the event to a module, so it is load-bearing, not cosmetic.
- **Past-tense naming** — `EmailVerifiedEvent`, not `VerifyEmailEvent`. Events state a fact that already
  happened; they are not instructions.
- **Primitives only** — `Guid`, `string`, `DateTime`, `decimal` and simple DTOs. Never domain entities or
  strongly-typed IDs, because events are serialized into the message store.
- **Carry the context handlers need** — `TenantId`, `UserId`, and the entity ID. A handler in another
  module cannot reach back into your schema to look things up.
- **Immutable records** — `sealed record` with `required` / `init` properties.

The event directories that exist today:

| Directory | Events |
|-----------|--------|
| `Wallow.Shared.Contracts/Identity/Events/` | Registration, login, MFA, password, email-change, organization and session events |
| `Wallow.Shared.Contracts/Inquiries/Events/` | `InquirySubmittedEvent`, `InquiryStatusChangedEvent`, `InquiryCommentAddedEvent` |
| `Wallow.Shared.Contracts/Notifications/Events/` | `NotificationCreatedEvent` |
| `Wallow.Shared.Contracts/Delivery/Events/` | `EmailSentEvent`, `SmsSentEvent`, `PushSentEvent` |

`Wallow.Shared.Contracts` has zero package dependencies by design — keep it that way.

## Handlers

A handler is a plain class with a `Handle` or `HandleAsync` method whose first parameter is the message
type. There is no per-handler registration step, but the *assemblies* are declared rather than
scanned: each module lists its own in `IWallowModule.HandlerAssemblies`
(`api/src/Modules/{Module}/*.Infrastructure/Modules/{Module}Module.cs`), `WallowModuleRegistry.All`
collects them, and `WallowModules.AddWallowModules` filters that list down to the modules the host
enabled. `api/src/Wallow.Api/Program.cs` hands exactly those assemblies to
`opts.Discovery.IncludeAssembly`, plus the host assembly and `Wallow.Shared.Infrastructure`, which
owns handlers but belongs to no module.

Because the list is per-module and filtered, **a disabled module's handlers are not discovered at
all** — the messages it used to consume simply go unhandled. That is a real behaviour change from the
old scan-every-loaded-`Wallow.*`-assembly mechanism, which found handlers whether or not their module
had been registered. Since every module declares both its `.Application` and its `.Infrastructure`
assembly unconditionally, a new handler in either layer of an *enabled* module still needs nothing
written anywhere.

Instance handlers typically receive dependencies through their primary constructor. Static handlers
receive them as method parameters.

Publishing an event does not require the publisher to know who consumes it. Several modules can handle
the same event independently: `EmailVerifiedEvent` is consumed both by
`Wallow.Notifications.Application/EventHandlers/EmailVerifiedNotificationHandler.cs` and by
`Wallow.Inquiries.Application/EventHandlers/EmailVerifiedInquiryLinkHandler.cs`, which back-links
inquiries that were submitted anonymously before the user verified that address.

## Handler isolation

**Handlers must never call other handlers.** Treat each Wolverine command, query or event handler
as an entry point. This rule covers both static and instance handlers.

| When you need to… | Use |
|---|---|
| Start a request from a controller | `InvokeAsync` with the command or query |
| Reuse work from a handler | A module application service with an ordinary method |
| Notify other modules of a fact | `PublishAsync` with an integration event |
| Queue independent work with its own retries | An asynchronous message, such as per-device push delivery |

Do not inject or construct another handler, call its `Handle` or `HandleAsync` method, or use
Wolverine's `InvokeAsync` inside a handler. Routing the call through a helper still creates
the same dependency. Queuing a command changes when errors and results become visible.
Use a service when the caller needs the work to finish before it can return.

When extracting a service, account for the middleware that used to run on the inner message.
Validate the service input before writes, preserve the tenant context and pass the cancellation
token through. Keep each handler's dependencies within a single module database context.

For example, `EmailVerificationNotificationHandler` renders the verification template and
calls `IEmailDeliveryService.SendAsync`. The service validates the email, saves a pending
record, calls the provider and saves the outcome. Other email consumers use the same service.
The architecture suite checks handler dependencies, direct calls and inline Wolverine
invocations, including calls through helpers in the same assembly.

## End-to-End Example

When a user verifies an email address, Inquiries can link existing inquiries independently of
the welcome email sent by Notifications.

**1. Publish the fact.** After verification succeeds, `AccountController.VerifyEmail` in Identity
publishes the [integration event](#integration-events) declared in
`api/src/Shared/Wallow.Shared.Contracts/Identity/Events/EmailVerifiedEvent.cs`.

```csharp
await messageBus.PublishAsync(new EmailVerifiedEvent
{
    UserId = user.Id,
    Email = user.Email!,
    FirstName = user.FirstName,
    LastName = user.LastName
});
```

**2. Handle it in Inquiries.** The consumer in
`api/src/Modules/Inquiries/Wallow.Inquiries.Application/EventHandlers/EmailVerifiedInquiryLinkHandler.cs`
uses its own repository and aggregate directly.

```csharp
public static class EmailVerifiedInquiryLinkHandler
{
    public static async Task HandleAsync(
        EmailVerifiedEvent message,
        IInquiryRepository repository,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        IReadOnlyList<Inquiry> unlinkedInquiries = await repository.GetUnlinkedByEmailAsync(
            message.Email, ct);

        if (unlinkedInquiries.Count == 0)
        {
            return;
        }

        string userId = message.UserId.ToString();

        foreach (Inquiry inquiry in unlinkedInquiries)
        {
            inquiry.LinkToSubmitter(userId, timeProvider);
        }

        await repository.SaveChangesAsync(ct);
    }
}
```

**3. Verify independence.** `MultipleHandlerSeparationTests` checks that the inquiry link
persists even when the Notifications consumer fails. Neither consumer calls the other.

## Transport and Durability

Wolverine is configured in `api/src/Wallow.Api/Program.cs` (the `builder.Host.UseWolverine(...)` block).
There are no broker transport packages in the build — `api/Directory.Packages.props` references only
`WolverineFx`, `WolverineFx.RuntimeCompilation`, `WolverineFx.FluentValidation`,
`WolverineFx.EntityFrameworkCore`, and `WolverineFx.Postgresql`. Messages are therefore delivered
**in-process, through Wolverine's local queues**. What this means operationally:

- **No broker to run or monitor.** Nothing to provision, and no network hop between publisher and
  handler.
- **No cross-process delivery.** An external service cannot subscribe to a Wallow event, and a second
  API instance does not see events published by the first. Everything happens inside the API process.
- **Handlers still run asynchronously.** `PublishAsync` queues the envelope and returns; the handler runs
  on a background thread. Do not rely on a handler's side effects being visible when the HTTP request
  that published the event returns.

Durability is not left in memory, though. Program.cs calls `PersistMessagesWithPostgresql(...)`
against the `DefaultConnection` database with
`opts.Durability.MessageStorageSchemaName = "wolverine"` in **every** environment, Testing
included — a host without a message store cannot execute a transactional handler chain at all
(`EfCoreEnvelopeTransaction` throws on the first one), and leaving Testing without a store would
make the transactional path the only path production takes but no test does. Outside the
`Testing` environment it then enables `UseDurableInboxOnAllListeners()` and
`UseDurableOutboxOnAllSendingEndpoints()`. Concretely:

| Behaviour | Effect |
|-----------|--------|
| Durable inbox | Envelopes are written to the `wolverine` Postgres schema before handling, giving at-least-once delivery with deduplication across a restart |
| Durable outbox | Messages are only released after the enclosing transaction commits, so a rolled-back request never emits an event |
| EF Core integration | `UseEntityFrameworkCoreTransactions()` enlists outgoing messages in the module's EF Core transaction |
| `Testing` environment | Postgres persistence still registers — Wolverine auto-migrates its `wolverine` schema into the test container on startup. `opts.Durability.Mode = DurabilityMode.Solo` skips leadership election, since every test class boots its own single-node host; only the durable inbox/outbox policies are skipped |

Because handlers are at-least-once, **write them idempotently** — the same event can be delivered twice
after a crash or a retry.

Retry and dead-letter policy lives in
`api/src/Shared/Wallow.Shared.Infrastructure.Core/Messaging/WolverineErrorHandlingExtensions.cs`, applied
via `opts.ConfigureStandardErrorHandling()`:

| Exception | Policy |
|-----------|--------|
| `TimeoutException` | Retry with cooldowns of 50 ms, 100 ms, 250 ms, then move to the error queue |
| `InvalidOperationException` | Retry 2 times, then move to the error queue |
| Any other exception | Retry once, then move to the error queue |

`ConfigureMessageLogging()` sets message-start logging to `Debug`.

## Message Middleware

Policies registered in Program.cs wrap every handler:

| Middleware | Location | Purpose |
|------------|----------|---------|
| `WolverineModuleTaggingMiddleware` | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/WolverineModuleTaggingMiddleware.cs` | Tags the current activity with `wallow.module` / `wallow.tenant_id` and records messaging metrics |
| `TenantStampingMiddleware` | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/TenantStampingMiddleware.cs` | Stamps the outgoing envelope with an `X-Tenant-Id` header from the tenant context |
| `TenantRestoringMiddleware` | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/TenantRestoringMiddleware.cs` | Restores tenant context on the handling side from that header |
| `WolverineAuthorizationMiddleware` | `api/src/Wallow.Api/Middleware/WolverineAuthorizationMiddleware.cs` | Validates tenant context on external messages |
| FluentValidation | `opts.UseFluentValidation()` | Runs command validators before the handler |

Tenant stamping and restoring are why a handler can rely on the correct tenant being ambient even though
it runs on a background thread, detached from the originating HTTP request.

## Observability

The tagging middleware emits three metrics from the `Wallow.Messaging` meter
(`api/src/Shared/Wallow.Shared.Kernel/Diagnostics.cs`):

| Metric | Type | Tags |
|--------|------|------|
| `wallow.messaging.messages_total` | Counter | `message_type`, `module`, `status` |
| `wallow.messaging.message_duration` | Histogram (ms) | `message_type`, `module`, `status` |
| `wallow.messaging.domain_events_published_total` | Counter | `event_type` |

The `wallow.` prefix follows the branding prefix passed to `Diagnostics.Initialize(...)`, and Prometheus
renders the dots as underscores. See the [Observability Guide](../operations/observability.md) for
dashboards and tracing.

## Event Catalog

The full inventory of events, their payload schemas, and which module consumes each one is generated
from the code itself rather than maintained by hand.
`api/src/Shared/Wallow.Shared.Infrastructure/AsyncApi/EventFlowDiscovery.cs` reflects over an
explicit assembly list at startup — the same `HandlerAssemblies` set Wolverine is given, with
`Wallow.Shared.Contracts` appended because that assembly hosts the event types themselves but no
handlers. It finds every `IIntegrationEvent` in a `Wallow.Shared.Contracts.*` namespace and every
Wolverine handler that accepts one, and renders an AsyncAPI 3.0 document plus a Mermaid flow diagram
at dev-only endpoints. Sharing one list is deliberate: the generator used to run its own
`AppDomain.CurrentDomain.GetAssemblies()` scan, which saw a *different* set from Wolverine's
depending on what had been loaded by the time each ran.

Adding an event to `Wallow.Shared.Contracts` and a handler for it is all that is required — the catalog
picks both up on the next restart. See the [AsyncAPI Event Catalog](../integrations/asyncapi.md) for the
endpoints and the generator internals.

## Adding a New Integration Event

1. Add a `sealed record` inheriting `IntegrationEvent` under
   `api/src/Shared/Wallow.Shared.Contracts/{Module}/Events/`, past-tense name, primitives only.
2. Publish it with `IMessageBus.PublishAsync(...)` from the owning module, including `TenantId`.
3. Add a handler class in the consuming module's Application layer with a `Handle`/`HandleAsync` method
   taking the event first and its dependencies after. No registration needed.
4. Make the handler idempotent — delivery is at-least-once.
5. Restart the API and confirm the event and its consumer appear in the AsyncAPI catalog.

## Related Documentation

- [Module Creation](module-creation.md) — adding a module and its contracts
- [Background Jobs](background-jobs.md) — Hangfire for time-based work, Wolverine for event-driven work
- [AsyncAPI Event Catalog](../integrations/asyncapi.md) — generated event inventory and flow diagrams
- [Audit Events](../operations/audit-events.md) — writing audit records from event handlers
- [Observability](../operations/observability.md) — messaging metrics and traces
