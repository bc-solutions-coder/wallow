# Messaging

## Overview

Wallow runs Identity, Branding, Notifications, Storage and Inquiries in one process.
The modules share contracts in `Wallow.Shared.Contracts` without referencing one another's
projects. Pick the interaction based on what the caller needs.

| Need | Mechanism | Example |
|------|-----------|---------|
| Run a command or query and await its result | `IMessageBus.InvokeAsync(...)` | Inquiries submits a request to its own handler. |
| Call a service owned by another module | Inject a shared interface | Branding calls `IStorageProvider` for a logo URL. |
| Announce a fact to independent consumers | `IMessageBus.PublishAsync(...)` | Identity publishes `EmailVerifiedEvent`. |
| Record a change inside an aggregate | `RaiseDomainEvent(...)` | An inquiry records `InquirySubmittedDomainEvent`. |

Keep commands and service interfaces local unless other projects need the contract.
`Storage/Commands/UploadFileCommand.cs` lives in Shared.Contracts and is dispatched by
`StorageController`. Identity owns its API key service and uses it directly.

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

Use a public `Handle` or `HandleAsync` method with the message as its first parameter.
Instance handlers can inject dependencies through the constructor. Static handlers take
them as additional method parameters. Both appear in the tree, including instance event
handlers such as Branding's `ClientRegisteredHandler`.

[Program.cs](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Program.cs)
gives Wolverine the host assembly, `Wallow.Shared.Infrastructure` and the
`IWallowModule.HandlerAssemblies` of each enabled module. Each shipped module declares
its Application and Infrastructure assemblies. Adding a conventional handler to one
of those assemblies needs no per-handler registration. A disabled module contributes
no handlers. The host excludes ASP.NET Core `IAuthorizationHandler` implementations
and can add a test assembly in Testing.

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

The development [AsyncAPI catalog](../integrations/asyncapi.md) uses the host's handler
assembly list plus `Wallow.Shared.Contracts`. Its
[EventFlowDiscovery](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure/AsyncApi/EventFlowDiscovery.cs)
reflection scan matches public **static** `Handle` and `HandleAsync` methods by their
first parameter's exact event type. It scans saga start and instance methods separately.
Ordinary instance handlers such as Branding's `ClientRegisteredHandler` can run in
Wolverine without appearing as consumers in the diagram. Check the handler source and
exercise delivery before concluding that an event has no subscribers.

## Adding a New Integration Event

1. Add a `sealed record` inheriting `IntegrationEvent` under
   `api/src/Shared/Wallow.Shared.Contracts/{Module}/Events/`, past-tense name, primitives only.
2. Publish it with `IMessageBus.PublishAsync(...)` from the owning module. Include `TenantId` for tenant-scoped work.
3. Add a handler class in the consuming module's Application layer with a `Handle`/`HandleAsync` method
   taking the event first and its dependencies after. No registration needed.
4. Make the handler idempotent — delivery is at-least-once.
5. Test the consumer and check the event schema in the development catalog after restarting the API.

## Related Documentation

- [Module Creation](module-creation.md) — adding a module and its contracts
- [Background Jobs](background-jobs.md) — Hangfire for time-based work, Wolverine for event-driven work
- [AsyncAPI Event Catalog](../integrations/asyncapi.md) — generated event inventory and flow diagrams
- [Audit Events](../operations/audit-events.md) — writing audit records from event handlers
- [Observability](../operations/observability.md) — messaging metrics and traces
