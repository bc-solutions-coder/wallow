# Messaging

## Overview

Wallow runs Identity, Branding, Notifications, Storage and Inquiries in one process.
Modules share public contracts through `Wallow.Shared.Contracts` and
`Wallow.Inquiries.Contracts`. Only the owner accesses a module's runtime. Pick the interaction based on what the caller needs.

| Need | Mechanism | Example |
|------|-----------|---------|
| Run a command or query and await its result | `IMessageBus.InvokeAsync(...)` | Inquiries submits a request to its own handler. |
| Call a service owned by another module | Inject a shared interface | Branding calls `IStorageProvider` for a logo URL. |
| Announce a fact to independent consumers | `IMessageBus.PublishAsync(...)` | Identity publishes `EmailVerifiedEvent`. |
| Record a change inside an aggregate | `RaiseDomainEvent(...)` | An inquiry records `InquirySubmittedDomainEvent`. |

Keep commands and service interfaces local unless other projects need the contract.
`Storage/Commands/UploadFileCommand.cs` lives in Shared.Contracts and is dispatched by
`StorageController`. Identity owns its API key service and uses it directly.

Start with the operation. A bounded read can use one service directly, as
`OrganizationClientBrandingController.GetBranding` does after checking ownership.
`GetFilesByBucketHandler` owns the paged file query. A write with several effects
belongs in its feature workflow. For example, `UpsertBrandingWorkflow` loads the row,
applies the aggregate change and commits the fact. `LogoRemovalPolicy` decides which
keys are safe to remove without calling the database or the storage provider.

Follow an operation and its outgoing fact from the repository root.

```bash
scripts/wallow-navigate.py http OrganizationClientBrandingUpsertBranding
scripts/wallow-navigate.py message ClientBrandingUpdatedEvent
./scripts/run-tests.sh branding all
./scripts/run-tests.sh arch
```

Domain events (`IDomainEvent`, `api/src/Shared/Wallow.Shared.Kernel/Domain/IDomainEvent.cs`) are an
internal implementation detail of a module. Integration events (`IIntegrationEvent`,
`api/src/Shared/Wallow.Shared.Contracts/IIntegrationEvent.cs`) are the published contract — once
another module handles one, changing its shape is a breaking change.

## Integration Events

An integration event is an immutable record in a public contracts project that inherits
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
| `Wallow.Shared.Contracts/Branding/Events/` | `ClientBrandingUpdatedEvent` |
| `Wallow.Shared.Contracts/Identity/Events/` | Registration, login, MFA, password, email-change, organization and session events |
| `Wallow.Inquiries.Contracts/Events/` | `InquirySubmittedEvent`, `InquiryStatusChangedEvent`, `InquiryCommentAddedEvent` |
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
`IWallowModule.HandlerAssemblies` of each enabled module. Each module returns one runtime
assembly. [IdentityModule](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/Wallow.Identity/IdentityModule.cs)
returns `Wallow.Identity`, which contains both local request handlers and inbound event
handlers. Contracts projects supply message types. A conventional handler in a runtime
needs no per-handler registration. A disabled module contributes
no handlers. The host excludes ASP.NET Core `IAuthorizationHandler` implementations
and can add a test assembly in Testing.

Publishing an event does not require the publisher to know who consumes it. Several modules can handle
the same event independently: `EmailVerifiedEvent` is consumed both by
`Wallow.Notifications/EventHandlers/EmailVerifiedNotificationHandler.cs` and by
`Wallow.Inquiries/EventHandlers/Identity/EmailVerifiedInquiryLinkHandler.cs`, which back-links
inquiries that were submitted anonymously before the user verified that address.

## Handler isolation

**Handlers must never call other handlers.** Treat each Wolverine command, query or event handler
as an entry point. This rule covers both static and instance handlers.

| When you need to… | Use |
|---|---|
| Start a request from a controller | `InvokeAsync` with the command or query |
| Reuse work from a handler | A module application service with an ordinary method |
| Notify other modules of a fact | `PublishAsync` with an integration event |
| Queue independent work with its own retries | An asynchronous message, such as legacy per-device push delivery. Managed push stores the audience and per-device attempts together in Notifications |

Do not inject or construct another handler, call its `Handle` or `HandleAsync` method, or use
Wolverine's `InvokeAsync` inside a handler. Routing the call through a helper still creates
the same dependency. Queuing a command changes when errors and results become visible.
Use a service when the caller needs the work to finish before it can return.

When extracting a service, account for the middleware that used to run on the inner message.
Validate the service input before writes, preserve the tenant context and pass the cancellation
token through. Keep each handler's dependencies within a single module database context.

For example, `EmailVerificationNotificationHandler` passes a protected operation
reference to `IIdentityMailDelivery`. The registration handler delegates separately to
`IWelcomeSmsQueue`. Both services resolve their private scope after tenant restoration.
The architecture suite checks handler dependencies, direct calls and inline Wolverine
invocations, including calls through helpers in the same assembly.

## End-to-End Example

**Incoming event.** The handler at
`api/src/Modules/Inquiries/Wallow.Inquiries/EventHandlers/Identity/EmailVerifiedInquiryLinkHandler.cs`
checks the resolved tenant against the event, loads only unclaimed matching rows with tracking
and calls `LinkToSubmitter`. Wolverine's EF middleware saves the changes. Replaying the event
cannot overwrite an existing owner.

**Outgoing event.** Follow `Features/UpdateInquiryStatus/` under the same runtime.
The handler calls `Inquiry.TransitionTo`. Raising a domain event alone does not publish it.
The mapper copies the event ID and timestamp. `Messaging/InquiryEventWriter.cs` enrolls
the scoped context in `IDbContextOutbox`, saves the row and publishes the message with
`X-Tenant-Id` inside one database transaction. It commits before clearing the domain event
and flushing dispatch. The three explicit writers use `[NonTransactional]` to prevent a
second transaction from the automatic middleware. Keep ordinary writes on the default path.

**Consumer.** With Notifications enabled, a submission has three independent handlers,
a status change has two and a comment has three. The host configures a durable inbox
for each of these local queues even in Testing. The in-app recipient key includes the event,
tenant, user and notification kind. Replay is safe for the stored row. SSE remains a live
hint and an external email provider can still observe a retry.

Run `scripts/wallow-navigate.py message InquirySubmittedEvent` to trace a route. Confirm
actual dispatch with `InquiryHttpTests` and isolated retries with `MultipleHandlerSeparationTests`.

## Transport and Durability

Wolverine is configured in `api/src/Wallow.Api/Program.cs` (the `builder.Host.UseWolverine(...)` block).
There are no broker transport packages in the build — `api/Directory.Packages.props` references only
`WolverineFx`, `WolverineFx.RuntimeCompilation`, `WolverineFx.FluentValidation`,
`WolverineFx.EntityFrameworkCore`, and `WolverineFx.Postgresql`. Messages are therefore delivered
**in-process, through Wolverine's local queues**. What this means operationally:

- **No broker to run or monitor.** Nothing to provision, and no network hop between publisher and
  handler.
- **Live delivery** uses the publishing host’s local queues. Wolverine does not broadcast each event
  to every replica. [Realtime](realtime.md) uses a separate Valkey channel for connected clients.
- **Durable takeover** lets a compatible worker recover unacknowledged work from a stopped worker
  through the same PostgreSQL message store. The recovering worker needs the corresponding queue,
  message contract and consumer. Drain pending work before disabling a receiving module.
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
`UseDurableOutboxOnAllSendingEndpoints()`. Those policies alone do not persist local queues.
[NotificationDeliveryExtensions](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/Wallow.Notifications/Registration/NotificationDeliveryExtensions.cs)
explicitly enables a durable inbox on each of the eight local Inquiries queues in every environment
where Notifications is enabled. The submission, status and comment facts reach three,
two and three independent receivers respectively. With Notifications disabled those
local receivers are absent.

The same registration makes fifteen Identity email receivers durable. Identity
stores the immutable audience, original deadline and credential material in a
protected issuance record. Notifications reads the record by operation ID and
binds the verified tenant before resolving scoped services. Six explicitly
authorized account events have their own platform queue in PostgreSQL.
Missing tenant data never promotes an organization event to platform mail.

A separate durable receiver handles `UserRegisteredEvent`. User management stamps
`X-Tenant-Id` when creating a tenant user. The handler passes the original header to the
welcome queue for comparison with the event and resolved scope. Registration and
the three Inquiries facts skip automatic tenant stamping so missing or contradictory
publisher metadata cannot be repaired from ambient context. A platform registration
has no eligible SMS tenant. The [SMS fixture](../development/testing.md#apprise-sms-test)
exercises verified consent independently of login mail.

Inquiry facts and envelopes commit together. Identity business writes, Valkey
and publication still commit separately. Durable local inboxes cover work
after publication. An earlier crash can require reconciliation or reissue.

When Branding is enabled, the host uses the existing separated queues for Identity's
`AuthAuditEventHandlers` and `ClientBrandingUpdatedHandler`. Both have explicit durable
inboxes. The audit queue also handles other Identity events. The Branding repository
commits the row and fact before flushing. After a failed flush, recover the saved
envelopes. Repeating the HTTP mutation could create a second fact.

| Behaviour | Effect |
|-----------|--------|
| Durable inbox | Envelopes are written to the `wolverine` Postgres schema before handling, giving at-least-once delivery with deduplication across a restart |
| Durable outbox | Messages are only released after the enclosing transaction commits, so a rolled-back request never emits an event |
| EF Core integration | `UseEntityFrameworkCoreTransactions()` enlists outgoing messages in the module's EF Core transaction |
| `Testing` environment | Postgres persistence still registers — Wolverine auto-migrates its `wolverine` schema into the test container on startup. `opts.Durability.Mode = DurabilityMode.Solo` skips leadership election, since every test class boots its own single-node host; the general endpoint policies are skipped and explicit durable queues remain enabled |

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

The [API serializer](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Infrastructure.Core/Messaging/ProtectedMessageStorage.cs)
uses ASP.NET Core Data Protection for the default JSON body before durable storage.
The content type is `application/vnd.wallow.protected-json`. The ordinary JSON reader
remains available to drain earlier work. All replicas need access to the same durable
key ring. Fence older workers before protected writes begin. Treat previously persisted
envelopes and backups as sensitive.

Keep credentials, destinations and content out of headers. Routing metadata remains
readable. For deserialized messages the dead-letter interceptor replaces free-form
exception text before storage. Diagnose failures by message ID and failure group.
Malformed inbound data can reach dead-letter storage before this interceptor runs.
Review legacy failures separately, including rows with no expiry.

## Message Middleware

The host applies these policies to the relevant handlers.

| Middleware | Location | Purpose |
|------------|----------|---------|
| `WolverineModuleTaggingMiddleware` | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/WolverineModuleTaggingMiddleware.cs` | Tags the current activity with `wallow.module` and `message_type` and records messaging metrics |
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

[PublicEventContracts](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/PublicEventContracts.cs)
lists the assemblies used for declarations by both the development [AsyncAPI catalog](../integrations/asyncapi.md)
and convention checks. The handler list comes from the enabled modules, host and shared infrastructure.
An event’s namespace supplies its source module in the catalog and in messaging telemetry.

The [catalog checks](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/PublicEventCatalogTests.cs)
compare public projects with the registry and inspect compiled publication calls. With all modules enabled,
the 47 declarations break down as follows.

| Publication and consumption | Count | Examples or exceptions |
| --- | ---: | --- |
| Producer and local consumer | 34 | Both Identity handlers receive `ClientBrandingUpdatedEvent`. One writes an audit entry. The other reads current branding before updating the OpenIddict display name. |
| Producer without a local consumer | 9 | `UserEmailChangedEvent`, `UserEmailChangeRequestedEvent`, `OrganizationArchivedEvent`, `OrganizationReactivatedEvent`, `OrganizationSettingsUpdatedEvent`, `UserMfaBackupCodesRegeneratedEvent`, `UserMfaDisabledEvent`, `UserMfaEnabledEvent`, `UserMfaLockoutClearedEvent` |
| Declaration only | 4 | `EmailSentEvent`, `SmsSentEvent`, `PushSentEvent` and `NotificationCreatedEvent`. The last one is distinct from the realtime envelope named `NotificationCreated`. |

`EmailChangeHandlers` declares methods for the two email-change events. Its plural class name
and absence of a Wolverine marker leave those methods unregistered. Changing that would enable
new logging of email addresses and requires a separate decision.

The [integration checks](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Api.Tests/Integration/EventCatalogIntegrationTests.cs)
compare consumer signatures with Wolverine’s actual registrations with Notifications enabled and disabled.
They also replay a fixed v1 Branding envelope through the registered serializer and both Identity consumers.

The two settings-change records belong to the shared kernel. They are outside the
public event catalog. `CachedSettingsService` invalidates entries directly on writes.
`SettingsCacheInvalidationHandlers` can also receive explicit messages. Its plural
name requires the Wolverine marker. The integration test invokes both through the
bus and checks that a different tenant's cache entry survives.

## Adding a New Integration Event

1. Put a past-tense sealed record inheriting `IntegrationEvent` in the owner's public contracts.
   Keep the base type in Shared.Contracts. Register any new public project in `PublicEventContracts` and review the catalog checks. Test the persisted name and JSON before changing an existing event.
2. Map the fact once. Carry the tenant and original event identity into the transaction.
3. Add a receiving handler in the consuming module and make its effect idempotent.
4. Verify actual delivery and rollback in the API integration suite. Check both AsyncAPI endpoints.

### Add a receiver to an existing fact

1. Trace the message with `scripts/wallow-navigate.py message InquirySubmittedEvent`.
   Check its owning contract, producers, existing receivers and the relevant module flags.
   A command has one owner. Add a receiver to a fact when an independent effect is needed.
2. Put a public `Handle` or `HandleAsync` method on a class ending in `Handler` in the
   consuming module's `EventHandlers` directory. Take the event first. Use one module
   context. Restore the supplied tenant and check that referenced records belong to it.
3. For work that must survive a restart, configure a durable local inbox at the actual
   receiver address. The separated queues above use the lower-case fully qualified
   handler name. Register the queue with the same module flag in Testing and production.
   Verify the publisher commits the outgoing envelope with the business write.
4. Add receiver tests in the consuming module. Cover duplicate delivery, cancellation,
   wrong tenant and a failed sibling. Update `PublicEventCatalogTests` for any intentional
   catalog change. Run `./scripts/run-tests.sh api integration` with Docker. Check the
   enabled and disabled handler graph, then dispatch through the real host. Follow
   `BrandingDeliveryTests` or `InquiryDeliveryTests` to interrupt the post-commit flush
   and prove recovery of each expected effect.

### Roll back a delivery change

Stop new sends first. Keep compatible receivers active while the old queue drains.
Preserve serialized type names, aliases, queue addresses, tenant headers and event IDs.
When moving a handler, keep the original route readable until stored, delayed and
failed work has been accounted for. Verify a saved envelope against the rollback
version before restoring writes.

Reconcile the committed row, durable acknowledgement and provider record before replay.
A lost email acknowledgement can leave a delivered email with no local confirmation.
Do not resend blindly. Recover only the outstanding effect. Keep uncertain logo keys
until the primary row establishes ownership. Remove old routing and registration
together only after the queue is clear.

## Related Documentation

- [Module Creation](module-creation.md) — adding a module and its contracts
- [Background Jobs](background-jobs.md) — Hangfire for time-based work, Wolverine for event-driven work
- [AsyncAPI Event Catalog](../integrations/asyncapi.md) — generated event inventory and flow diagrams
- [Audit Events](../operations/audit-events.md) — writing audit records from event handlers
- [Observability](../operations/observability.md) — messaging metrics and traces
