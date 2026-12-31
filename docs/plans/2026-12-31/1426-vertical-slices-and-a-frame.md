**status: active**

# Consistent vertical slices and A-Frame workflows in Wallow

The goal is for a developer or agent to find an operation, identify the code that decides its outcome and change it safely from one example. Keep the five-module monolith. Make the operation folder the starting point, the business rule independently testable and the effects explicit.

**Starting revision** · [Wallow after #455](https://github.com/bc-solutions-coder/wallow/commit/dbf6fb03da36d1f59e7f5dc8c2b31f3c9ebd490a). This plan follows the [completed transition](../2026-12-30/2115-architecture-transition.md). It covers backend structure, tests, supporting tools, one additive inquiry API change and its consumers. **Finbuckle is a separate project.** Keep the existing tenant provider, resolution order, query filters and message propagation throughout. No provider packages, dual resolution or tenant data migration belong here.

**Scope** · 7 phases, 23 steps and 75 tasks. Start with `1.1.1`. The first behavior to prove is API key quota enforcement under concurrency. The first substantial extraction is the Branding write workflow. Existing Inquiries writes remain the reference.

**Done means** every original operation has a discoverable production path and behavior test, all five modules follow the same decision rules, both summary reads are bounded, and the integrated revision passes the compatibility, tenant and release checks. There is no target handler count.

## Delivery map

| Phase | Deliverable | Depends on | First place to look |
| --- | --- | --- | --- |
| 1 | Baseline, decision rules and architecture checks | Merged #455 | `FeatureStructureTests` and `ModuleLayoutCoverageTests` |
| 2 | One API key creation path, owner quota proof, one scope read | 1 | Identity · ApiKeys and Scopes |
| 3 | Separate HTTP, logo decisions and recovery | 1 | Branding · UpsertBranding and DeleteLogo |
| 4 | Consistent storage and notification operations, reliable events | 1, 3 | Storage · UploadFile and Notifications · SetChannelEnabled |
| 5 | Remaining 105 Identity actions, protocol and job checks | 2, 3 | Identity · Users, Organizations and Account |
| 6 | Seven existing inquiry slices, bounded summaries and Web adoption | 1, 4 | Inquiries · GetInquiries and UpdateInquiryStatus |
| 7 | Enforced conventions, agent guidance, compatibility and release | 2–6 | CI, guides and acceptance record |

Work in phase order by default. After phase 1, Branding can proceed independently of Identity. Once the pilots pass, the remaining Identity work and Storage work can proceed separately. Land the server addition before switching the Web reader. Keep shared test files, OpenAPI and SDK regeneration under one integration owner at a time.

Use one integration branch with small, reversible commits per step and one final PR into `main`. Keep the application runnable after each phase. A phase is complete when all its tasks and its exit checks pass. For every step record the revision, commands, result, behavior or data changes and rollback point in the [evidence log](#evidence-log). Check off only verified work. If an investigation justifies leaving code intact, record the evidence instead of adding a wrapper.

## The implementation standard

**Vertical slice** means everything specific to an operation starts under its feature folder. **A-Frame** means the coordinator loads facts from infrastructure, calls a decision that works on values or domain objects, then commits the resulting changes and effects. A read with no decision may end at the projection. Reusable invariants stay on the aggregate or a narrowly named policy inside the owning module.

| Choose by behavior | Production path | Example and proof |
| --- | --- | --- |
| Simple read or thin adapter | Action → existing owner → HTTP response | `Users/GetUsers` calls one query service. Test tenant, permission and response mapping. |
| Query with its own data shape | Action → query → one handler → private context or query service → projection | `GetInquiries`. Exercise translated PostgreSQL queries and data bounds. |
| Write with decisions or multiple effects | Action → one coordinator → policy or aggregate → explicit persistence and effects | `UpdateInquiryStatus`. Test state transitions separately from concurrency and commit behavior. |
| Independent reaction | Committed fact → registered consumer → consumer-owned effect | `InquiryStatusChangedEvent`. Test delivery, tenant restoration and sibling failure. |

A coordinator can be a Wolverine handler or a feature-local class called directly. Keep an existing single service call when it already owns the workflow. Prefer Wolverine for a named request with pipeline behavior or an existing message boundary. Prefer a local class when handling a request stream, secret or protocol-specific resource. Do not add a forwarding handler to meet a count. A handler must never invoke another handler inline, including through helpers. Extract a shared service or domain rule where two operations genuinely need it.

**Proposed placement** · Paths are relative to `api/src/Modules/{Name}/Wallow.{Name}/`. Names marked “proposed” are design examples. Keep established namespaces, routes, handler identities and contract names where compatibility depends on them.

```text
Identity runtime
  Features/ApiKeys/CreateApiKey/
    ApiKeysController.CreateApiKey.cs      HTTP binding, caller, response
    CreateApiKeyRequest.cs                 existing public input
    ApiKeyCreatedResponse.cs               existing one-time output
    CreateApiKeyWorkflow.cs                proposed coordinator
    ApiKeyCreationPolicy.cs                proposed value-only decisions
  Services/ApiKeyService.cs                existing credential lifecycle
  Repositories/ApiKeyRepository.cs          persistence and quota serialization

Inquiries runtime
  Features/UpdateInquiryStatus/
    InquiriesController.UpdateInquiryStatus.cs
    UpdateInquiryStatusRequest.cs
    UpdateInquiryStatusCommand.cs
    UpdateInquiryStatusValidator.cs
    UpdateInquiryStatusHandler.cs
    InquiryStatusChangedMapper.cs
  Domain/Entities/Inquiry.cs                legal state transitions
  Messaging/InquiryEventWriter.cs           transaction, tenant header and recovery
Inquiries contracts
  Events/InquiryStatusChangedEvent.cs       stable cross-module payload
Notifications runtime
  EventHandlers/InquiryStatusChangedNotificationHandler.cs
  EventHandlers/InquiryStatusChangedSseHandler.cs
  Registration/InquiryDeliveryExtensions.cs
```

Mirror features under `api/tests/Modules/{Name}/Wallow.{Name}.Tests/Features/`. Keep cross-operation tests under their real setup and name the executable scenario in [SharedFeatureTests.json](../../../api/tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json). A folder match establishes where to look. A test must also assert the observable result of the live path.

**How to decide whether to extract code** · If a change to a product rule requires constructing a controller, supplying an HTTP object or mocking an EF context, identify the smallest decision that can use values instead. For example, “may this owner create one more active key?” takes the current count and limit. The coordinator obtains that count under the correct lock. The policy cannot create the key. The same boundary lets a logo cleanup policy select a safe key without deleting it.

**Boundaries that stay fixed**

- Retain partial MVC actions, one runtime per module, API keys inside Identity, OpenIddict protocol ownership and the current feature flags. Preserve permission attributes, denial behavior, Problem Details, OpenAPI IDs, generated clients and existing route shapes.
- Keep requests and private DTOs local. Use module-owned contracts for facts needed by another module. Retain existing shared contracts and public namespaces. No speculative contract projects or new mediator, repository base class or orchestration framework.
- Each write has one persistence owner. Keep at most one EF context visible in a Wolverine handler chain. Use tracking deliberately. Persist facts and required outgoing work together when atomicity is required. Keep email, SSE, files and caches outside the database transaction and define their recovery behavior.
- Maintain persisted message aliases, deadlines, queue identities, job signatures, active sessions and previously issued keys. Check old readers before removing a serialized type. Never replay an external effect blindly after an uncertain acknowledgement.

## Phase 1 · Establish the baseline and enforce safe boundaries

**Outcome** · A new contributor can classify an operation and the build rejects new dependency violations.

### 1.1 · Freeze what works

- [ ] **1.1.1** Record the base and working SHAs, clean status, SDK pins, module registry and enabled-module combinations. Reproduce the architecture and navigation checks in the verification matrix. The reviewed baseline was 324 architecture tests and 156 published operations. Explain every change in counts.
- [ ] **1.1.2** Inventory every action, operation ID, route, policy, entry file, actual first call, decision owner, effect owner and behavioral test. Key rows by module and controller action. Include the two signed local storage actions, the seven named Identity adapter methods and non-HTTP work separately. Use the module totals below to detect omissions.
- [ ] **1.1.3** Snapshot OpenAPI, generated SDK and API errors, active event topology, existing migrations, job type names and supported toggle combinations. Use synthetic fixtures for two tenants, an owner in both, a service account, a denied caller and optional Notifications disabled. Never store credentials in evidence.

### 1.2 · Make the decision rules easy to use

- [ ] **1.2.1** Add the four choices above to the [module guide](../../../docs/architecture/module-creation.md). Give one working path and one test path per choice. Explain the explicit exceptions for shared commands, direct reads, signed streams and OpenIddict.
- [ ] **1.2.2** Extend [wallow-navigate.py](../../../scripts/wallow-navigate.py) to report the action’s actual call, request type when visible, handler or service candidate, tests and unresolved references. Separate name matches from proven dispatch. Keep lookup offline and deterministic. Handle partial classes, static and instance handlers and shared requests.
- [ ] **1.2.3** Add fixtures to `scripts/ci/test_wallow_navigate.py` covering ScopesList, API key creation, presigned download, notification type preferences, a missing owner and a misleading same-folder handler. Retain all prior route checks.

### 1.3 · Add architecture checks before moving behavior

- [ ] **1.3.1** In `api/tests/Wallow.Architecture.Tests` scan every project under `api/src/Shared`. Normalize relative references and inspect compiled dependencies. Reject references back to business modules or Wallow hosts. Include a failing synthetic project, a valid shared reference and a newly discovered project. Seven shared projects currently qualify.
- [ ] **1.3.2** Extend existing domain and API rules across all five runtimes. Keep EF, messaging, HTTP and module infrastructure out of decision code. Prohibit direct EF use in actions. Retain only the existing ASP.NET Identity base type allowances and documented adapters. Add negative and positive fixtures so an empty scan cannot pass.
- [ ] **1.3.3** Build an advisory Roslyn check for a colocated request that an action bypasses while duplicating the handler’s repository call. Include a genuinely used local request, shared-query reuse, a plain service read and a duplicate. Report actionable paths. Keep uncertain dynamic calls advisory.
- [ ] **1.3.4** Preserve [handler isolation](../../../api/tests/Wallow.Architecture.Tests/HandlerIsolationTests.cs), one handler per request, valid multi-consumer events, test ownership and deny-by-default checks. Classify findings as keep, consolidate, extract or investigate. Record an owner and removal condition for each temporary exception.

**Exit** · Baseline reproduced, all 158 original actions indexed for review, fixtures prove the new checks catch violations and existing runtime behavior is untouched.

**Rollback** · Revert a faulty new check or navigation change in isolation. Retain the baseline and the existing CI gates.

## Phase 2 · Prove the pattern in Identity

**Outcome** · Four actions have one clear owner each. The per-user API key limit holds across organizations. The suspected race remains a hypothesis until tested.

### 2.1 · Characterize API key creation and quota enforcement

- [ ] **2.1.1** Trace [CreateApiKey](../../../api/src/Modules/Identity/Wallow.Identity/Features/ApiKeys/CreateApiKey/ApiKeysController.CreateApiKey.cs), `ApiKeyService`, `ApiKeyRepository` and every issuance entry. Capture the existing validation order, permission and tenant failures, service-account restrictions, public error codes, 201 response and Location.
- [ ] **2.1.2** Extend [ApiKeyLifecycleTests](../../../api/tests/Modules/Identity/Wallow.Identity.IntegrationTests/ApiKeys/ApiKeyLifecycleTests.cs) with two independent PostgreSQL scopes competing for the last slot. Coordinate the starts with a barrier and a deadline. Exercise one and two organizations for the same owner, plus distinct owners. Collect committed rows and both results. Avoid sleep-based race tests.
- [ ] **2.1.3** Verify active, expired and revoked key counts at a controlled clock boundary. Confirm the owner-wide aggregate allows no row data to cross tenants. Prove the other owner is unaffected and existing keys remain usable in their original organization.

### 2.2 · Give one component responsibility for issuance

- [ ] **2.2.1** Move rules for permitted scopes and quota outcomes into a value-based policy. Keep request binding, claims extraction, authentication and HTTP mapping at the edge. Resolve service-account permissions through the existing validator. Pass only the needed facts into the decision.
- [ ] **2.2.2** Add the feature-local workflow described above. Reuse the existing key service for credential creation. Replace independent controller count and insert calls with one authoritative issuance operation. Keep quota validation and insertion under the same persistence owner even if another component calls the service. Keep the configured `ApiKeys:MaxPerUser` default and expiry semantics.
- [ ] **2.2.3** If serialization is missing, acquire a stable owner-scoped database lock before recounting and inserting in the same transaction, with a fresh count on retry. Prefer a lock on an existing stable owner row when every issuance path shares it. Verify lock ordering, absence of unrelated owner blocking, cancellation and rollback. If an existing guarantee is sufficient, document it and retain the regression test.
- [ ] **2.2.4** Prove exactly one committed key and one limit result when one slot remains. Exercise transient failures and uncertain commits without blind reissuance. Return the secret once, keep it out of logs, event payloads and caches, and keep list and revoke scoped. Verify the existing bearer and scoped-key journeys end to end.

### 2.3 · Remove ambiguity from ScopesList

- [ ] **2.3.1** Trace [ScopesController.List](../../../api/src/Modules/Identity/Wallow.Identity/Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs) and `GetApiScopesHandler`. Both call the repository and use `ApiScopeDto.From`. Confirm the handler’s actual callers, queued messages, exported consumers and registration before removing anything.
- [ ] **2.3.2** Prefer the direct query for an HTTP-only catalog. Remove the redundant request and handler only after confirming safe retirement. If another caller needs them, dispatch the existing request once or share one query owner and keep any required compatibility adapter. Consolidate assertions onto the surviving behavior.
- [ ] **2.3.3** Assert one catalog query, unchanged global scope metadata and ordering, blank, omitted, valid and unknown category handling, 401 and missing `ScopeRead` denial. Verify `ScopesList`, generated functions, the Web client registration form and the navigator agree. No new database migration.

**Exit** · Three API key actions and the scope read have verified owners. The PostgreSQL quota test passes across tenants. No duplicate scope workflow, new grants, secret exposure or SDK diff.

**Rollback** · Separate issuance correctness from code movement. Retain any verified quota fix while reverting an adapter change. Restore the old scope action and its request together if compatibility breaks.

## Phase 3 · Extract the Branding workflow

**Outcome** · All three Branding actions have explicit owners. Recovery no longer depends on constructing an MVC controller.

### 3.1 · Capture the observable contract

- [ ] **3.1.1** Trace `GetBranding`, [UpsertBranding](../../../api/src/Modules/Branding/Wallow.Branding/Features/UpsertBranding/OrganizationClientBrandingController.UpsertBranding.cs) and `DeleteLogo`. Record owner and organization checks, reserved names, file restrictions, omitted fields, JSON normalization, response shapes and event payloads. Keep organization branding in Identity distinct from client branding.
- [ ] **3.1.2** Run [LogoWriteTests](../../../api/tests/Modules/Branding/Wallow.Branding.Tests/Features/UpsertBranding/LogoWriteTests.cs) before extraction. Add missing cases for unauthorized access, invalid uploads, duplicate registration, partial upload, concurrent replacement, deletion, cache staleness and unknown commit outcome.

### 3.2 · Split decisions from I/O

- [ ] **3.2.1** Keep multipart binding, HTTP errors and caller context in the action. Move orchestration to proposed `Features/UpsertBranding/UpsertBrandingWorkflow.cs`. Pass validated input, a bounded stream or storage abstraction and the resolved owner. Keep request streams inside the request lifetime.
- [ ] **3.2.2** Keep legal updates on `ClientBranding`. Define a small policy that decides which object, if any, can be removed given the previous, candidate, displaced and confirmed current keys. Test its decision table without files, DB or HTTP. Unknown ownership means retain and reconcile.
- [ ] **3.2.3** Preserve the existing save-and-publish transaction and the single retry against registration’s winning row. Upload before recording the new key, evict after a confirmed commit, delete only a proven displaced object. Re-read after ambiguous outcomes. Keep cleanup retry and logging separate from the decision.

### 3.3 · Reuse the safe behavior and verify it

- [ ] **3.3.1** Apply the same policy to `DeleteLogo` without calling the upsert handler. Share a module-local helper only where both operations require identical rules. Keep `GetBranding` as a thin read through its existing cache owner.
- [ ] **3.3.2** Verify simultaneous operations preserve the winning logo, failures keep the original readable, cache refresh reflects committed data, optional modules still start and the event retains its original consumer contract. Move workflow assertions out of controller setup while keeping HTTP tests.

**Exit** · All three paths pass the original and new failure cases. No controller performs storage compensation or database retry decisions. The latest committed logo remains readable.

**Rollback** · Restore the previous workflow as one unit. Keep both uncertain keys until the committed reference is known. Never delete an object solely because a request timed out.

## Phase 4 · Apply the standard to Storage, Notifications and messages

**Outcome** · All 39 HTTP actions and the additional message-only features in these modules have one production path each. Delivery contracts survive the changes.

### 4.1 · Review all 20 Storage actions

- [ ] **4.1.1** Review bucket, file, tenant and user settings reads. Keep direct service calls when they fully own the behavior. Move substantial query logic to the operation folder. Preserve filters, paging, permission checks, stream lifetime and missing-object responses.
- [ ] **4.1.2** Review upload, presigned completion, delete and settings writes. Separate file eligibility, size and ownership decisions from object-store operations. Prove denied requests leave no objects, a failed write preserves the committed reference and the orphan sweep cannot remove a live object.
- [ ] **4.1.3** Document `Download` as a deliberate consumer of `GetPresignedUrlQuery`. Keep the redirect and the two signed `LocalStorageController` actions distinct. Verify valid and invalid signatures, expiry, wrong method, content type, stream disposal and the two actions’ exclusion from the SDK.
- [ ] **4.1.4** Keep `UploadFileCommand` in its existing contract and confirm exactly one registered handler. Exercise module toggles, storage-provider failure and the Branding consumer. Verify no direct dependency on another runtime.

### 4.2 · Review all 19 Notifications actions and six non-HTTP feature folders

- [ ] **4.2.1** Trace inbox, unread-count, read-state, preference and device actions. Exercise different users and tenants, preference suppression and repeated requests. Keep `SetNotificationTypeEnabled` routed through `SetChannelEnabledCommand` with its existing notification type.
- [ ] **4.2.2** Review push configuration, public key reads, rotation, retirement and delivery. Keep configuration and provider access out of decision code. Preserve key visibility rules, activation boundaries, provider errors, retries and existing payloads.
- [ ] **4.2.3** Classify `ArchiveNotification`, `DeliverPush`, `GetChannelPreferences`, `GetEmailPreferences`, `SetChannelPreference` and `UpdateEmailPreferences` by real invocation or retained compatibility. Check handlers declared in request files. Look for jobs and queued envelopes before removing an apparently unused type.

### 4.3 · Verify contract and delivery ownership

- [ ] **4.3.1** Compare the [public catalog tests](../../../api/tests/Wallow.Architecture.Tests/PublicEventCatalogTests.cs) and `EventCatalogIntegrationTests` to registered producers and consumers. The snapshot has 47 public declarations, including four declaration-only types and nine published without a consumer. Preserve intentional states. Record the reason for any delta.
- [ ] **4.3.2** Trace the three Inquiries facts through their mappers, `InquiryEventWriter`, the outbox, tenant restoration and [durable delivery registration](../../../api/src/Modules/Notifications/Wallow.Notifications/Registration/InquiryDeliveryExtensions.cs). Expect three submission, two status and three comment handlers with Notifications enabled. Confirm independent queues and stable event IDs.
- [ ] **4.3.3** Exercise a failed email sibling, duplicate delivery, producer loss after commit, replay, Notifications disabled, tenant mismatch, internal comments, recipient preferences and SSE reconnection. Assert external calls only where allowed. Record residual duplicate-mail risk when provider acknowledgement is lost.
- [ ] **4.3.4** Inventory scheduled and background work across all modules. Include `RetryFailedEmailsJob`, `OrphanedObjectSweepJob`, Identity’s three pruning jobs and service-account tracking. Verify serialized job names, tenant restoration, retries, cancellation and startup with optional modules disabled.

**Exit** · Storage 20/20 and Notifications 19/19 reviewed. All six non-HTTP folders and the job and event inventory have a disposition. Public integration contracts, active recipients and module toggles have behavior-level evidence.

**Rollback** · Revert each producer or receiver change with its registration. Keep old consumers available for queued work. Reconcile uncertain effects before replay and preserve durable records.

## Phase 5 · Finish the remaining Identity operations

**Outcome** · All 109 ordinary Identity actions have one predictable execution path. Phase 2 covered four. This phase accounts for the remaining 105 and checks the special adapters separately.

Process one resource at a time. For each action trace the controller root, feature file and live service or message. Keep a thin adapter, consolidate duplicate paths or extract the smallest coherent decision and coordinator. Move tests with behavior. Do not independently implement a rule already owned by an Identity service.

### 5.1 · Low-risk reads and configuration · 20 actions

- [ ] **5.1.1** Review Users (8), Roles (2) and Me (1). Preserve the difference between the global directory and tenant-scoped roles, account status and role changes. Verify paging, denied callers and a second tenant. Use `Users/GetUsers` as the direct-read reference.
- [ ] **5.1.2** Review IdentitySettings (7). Separate validation and override precedence from repository and cache access. Test tenant defaults, user overrides, removal, cross-tenant access and cache invalidation.
- [ ] **5.1.3** Review Setup (2). Retain the two existing handlers, anonymous status constraints and first-admin bootstrap safeguards. Exercise concurrent initialization and prove setup closes when an eligible administrator exists.

### 5.2 · Organization and client lifecycle · 51 actions

- [ ] **5.2.1** Split Organizations (26) into directory and settings, membership decisions, and lifecycle and branding changes. Reuse `LastOwnerGuard` and existing access policies. Test conflicting member decisions, last-owner protection, role visibility, suspension, restore and session effects.
- [ ] **5.2.2** Review Invitations (5). Separate expiry, membership and authorization decisions from token handling, writes and notification delivery. Test concurrent acceptance, already-used invitations, wrong tenant, cancellation and failed mail.
- [ ] **5.2.3** Review Clients (6) and OrganizationClients (14) in small batches. Keep client registration, suspension, secret rotation and observability workflows with their current service owner. Exercise ownership, repeated transitions, display-name synchronization and credential disclosure rules. Confirm Branding interacts through the public seam.

### 5.3 · Authentication and user sessions · 34 actions

- [ ] **5.3.1** Process Account (20) by registration and account recovery, sign-in and passwordless flows, external-provider callbacks, then logout. Leave cookie, redirect, challenge and validation semantics at the protocol edge. Keep decision code free of MVC and provider clients. Exercise success, rejection, expiration and replay.
- [ ] **5.3.2** Process Mfa (9) with the existing services for enrollment, challenge, recovery, lockout and administrative reset. Preserve rate limits, token lifetime and audit behavior. Verify no secret enters an event, log or new response field.
- [ ] **5.3.3** Process AuthorizeContext (1), MeAuthorizations (2) and Session (2). Keep consent and revocation decisions explicit. Verify withdrawn consent invalidates access, session revocation cannot affect a different tenant and forward and back-channel logout still work.

### 5.4 · Prove the protocol boundary and close Identity

- [ ] **5.4.1** Check the seven methods in [IdentityAdapterTests](../../../api/tests/Wallow.Architecture.Tests/Modules/IdentityAdapterTests.cs), including both Userinfo verbs and the development-only test action. Keep these outside ordinary feature counting. Exercise discovery, authorize, token, userinfo and logout over HTTP, including denied flows and production exclusion of test support.
- [ ] **5.4.2** Run the Identity integration project, handler compilation, cross-tenant tests and Auth, Web and external-client journeys. Compare established authorization metadata, logout frames, cookie behavior, API key validation and token claims. Record a pass or blocker per journey.
- [ ] **5.4.3** Reconcile 4 + 20 + 51 + 34 = 109 actions with navigation output. Check the known direct, dispatched and shared paths. Remove orphaned helpers only after verifying inbound callers, generated clients, plugin use and persisted type names.

**Exit** · Every Identity action has a tested owner and a recorded disposition. All protocol adapters remain explicit. No route, grant, generated client, job name or authentication behavior changes.

**Rollback** · Revert a resource batch and its registrations together. Retain a compatible session and job reader. Stop on token, logout or tenant regressions before proceeding to the next batch.

## Phase 6 · Complete Inquiries and introduce bounded reads

**Outcome** · The seven existing inquiry behaviors remain compatible. The Web dashboard can load a bounded page, and both tenant and submitter audiences have an additive summary API.

### 6.1 · Verify the reference slices and measure the baseline

- [ ] **6.1.1** Review all seven folders under [Inquiries Features](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Features). Check permissions and visibility on detail and comments. Verify the three write paths still produce exactly the intended fact. Keep the original status row lock, tenant predicate, retry verification and writer behavior unless a proven defect requires change.
- [ ] **6.1.2** Re-run transition, invalid input, competing writer, lost acknowledgement, producer recovery and optional Notifications tests. Keep the transition matrix independent of HTTP and database work. Confirm unrecognized legacy status filters, missing resources, repeated transitions and public versus internal comment handling.
- [ ] **6.1.3** Measure the current `GetInquiries` and `GetSubmittedInquiries` queries on disposable PostgreSQL with small and large synthetic tenants. Include equal creation times, a selective status filter and long messages. Record fixture sizes, SQL, plans, database calls, row and byte counts and repeated warm request p50/p95 on the same machine.

### 6.2 · Design a compatible read contract

- [ ] **6.2.1** Keep `GET /v1/inquiries` and `GET /v1/inquiries/submitted` returning their existing arrays. Propose `GET /v1/inquiries/summaries` and `GET /v1/inquiries/submitted/summaries` in new `GetInquirySummaries` and `GetSubmittedInquirySummaries` feature folders. Verify route precedence, unique operation IDs and generated names before wiring consumers.
- [ ] **6.2.2** Use a response with `items` and nullable `nextCursor`. Select ID, name, company, status and creation time only. Exclude message, email, phone, submitter ID and IP. Start with a page size of 25 and a maximum of 100. Return a documented validation problem for invalid limits or invalid cursors. Keep these proposed defaults explicit in the new OpenAPI examples.
- [ ] **6.2.3** Require `InquiriesRead` for the tenant list. Preserve status filtering there. Derive submitter identity from the current caller and return an empty page for service accounts or missing user IDs, consistent with the existing submitted list. Apply tenant, submitter and status constraints on every page regardless of cursor input.
- [ ] **6.2.4** Use an opaque versioned cursor bound to the audience, tenant, relevant caller and filters. Use the platform’s established protection and shared key storage where needed. Reject a cursor from another context without revealing data. Keep authorization independent of cursor validity. Document live-list semantics when a row changes status between pages.

### 6.3 · Build and test the projections

- [ ] **6.3.1** Implement one local query and handler per new operation. Share the small summary projection and paging predicate inside Inquiries. Use no tracking, order by `CreatedAt DESC, Id DESC`, seek past the exact last returned pair and request `limit + 1`. Use the extra row only to detect a next page. Avoid a total count.
- [ ] **6.3.2** Prove provider-side filtering, sorting and limiting with the actual strongly typed ID converter and PostgreSQL timestamp precision. Verify the key comparison translates before relying on it. Fail tests on client-side paging, per-row fetches or loading detail columns.
- [ ] **6.3.3** Exercise first, middle, last and empty pages, exact multiples, identical timestamps, insertion between requests, malformed and mismatched cursors, status changes and a second tenant. A stable fixture must yield each expected ID exactly once. Assert one bounded list query after authorization and no more than the requested number of items.
- [ ] **6.3.4** Compare the same workloads and plans from 6.1. Add a tenant and ordering index or a selective variant only if measurements justify it. Isolate any index migration, estimate write and lock costs, test upgrade and rollback, and leave the older API compatible. Record the measured tradeoff.

### 6.4 · Move the dashboard safely

- [ ] **6.4.1** Generate the SDK and API error package from the running API. Review additive paths, schema and exported functions. Preserve existing response types and public operation names. Add both slices to action ownership, handler discovery, navigation and the architecture tests. Expect two additional published operations if both proposed routes ship.
- [ ] **6.4.2** Update `apps/wallow-web/src/features/inquiries/api.ts`, exports, the [dashboard loader](../../../apps/wallow-web/src/app/routes/dashboard/inquiries/index.tsx) and [InquiryList](../../../apps/wallow-web/src/features/inquiries/components/InquiryList.tsx). Reuse the initial server-rendered page and provide an accessible load-more interaction with loading, retry, empty and end states. Keep detail reads unchanged.
- [ ] **6.4.3** Update `InquiryDetail` status invalidation, `CreateInquiryForm`, realtime listeners and any other first-party list consumers. Separate cache keys by audience, tenant, filter and page. Reset pages on caller, tenant or filter change. Verify no stale rows survive switching organizations.
- [ ] **6.4.4** Test SSR and hydration, browser navigation, load more, create, change status, reconnect, denied and cross-tenant cases. Recheck both legacy arrays with an older client. Document client migration. Retiring or silently truncating legacy arrays requires separate work.

**Exit** · Existing contracts are intact. New queries are bounded, translated, authorized and measured. No duplicate or missing rows on an unchanged data set. The dashboard uses bounded reads and its cache follows the active tenant.

**Rollback** · Revert the Web reader first to the still-supported old queries. Retain additive routes while a client may depend on them. Remove an optional index separately only after checking live traffic and query plans.

## Phase 7 · Make consistency the default

**Outcome** · The next developer or agent can choose a pattern, find the tests and verify a change without reading this plan.

### 7.1 · Finish the ownership audit

- [ ] **7.1.1** Rebuild the inventory from the final tree. Reconcile every original action, the additive summary features, public contracts, six message-only folders, protocol adapters and scheduled work. Record the production owner, decision, effect, test and evidence for each change or keep decision.
- [ ] **7.1.2** Resolve every confirmed bypass, unused request and duplicate registration. Promote only deterministic checks to blocking CI after their positive and negative fixtures pass across all modules. Keep a narrow, tested exemption for legitimate reuse. Report uncertain dynamic cases separately and review them manually.
- [ ] **7.1.3** Add a CI run of the navigation check and its tests if absent. Ensure the required workflow includes architecture and handler compilation checks on code changes. Preserve branch protection, security scans and existing gates. Verify a sample violation fails with the exact operation, offending path and corrective action.

### 7.2 · Teach the workflow with executable examples

- [ ] **7.2.1** Update `api/AGENTS.md`, the navigation skill, module READMEs and the [messaging guide](../../../docs/architecture/messaging.md). Put the short decision rule and verification commands at the entry point. Link to maintained examples instead of duplicating a large architecture document.
- [ ] **7.2.2** Document test ownership, direct versus dispatched paths, event versus command, how to add a receiver and how to preserve persisted identities. Include a bounded query, a policy-bearing write and an operation that safely calls a service directly.
- [ ] **7.2.3** Run a clean-checkout exercise using only the entry guide and navigator. Trace `ScopesList`, `ApiKeysCreateApiKey`, an inquiry status update, a signed download and an email consumer. Locate action, owner, policy where present, effects and tests. Correct any misleading output. Keep no throwaway feature in the final diff.

### 7.3 · Verify the integrated revision

- [ ] **7.3.1** Run the full verification matrix from a clean checkout using disposable infrastructure. Record SHAs, SDK versions, commands, suite counts, failures and explicit skips. Re-run any failing suite after addressing its cause. Include the browser, deployment smoke and security jobs required by the repository.
- [ ] **7.3.2** Compare the final OpenAPI, SDK, event and schema snapshots with phase 1. Permit only documented additions. Verify existing session cookies, bearer tokens, scoped keys, background jobs and durable messages still work across the upgrade. Test enabled and disabled module configurations.
- [ ] **7.3.3** Rehearse rollback with synthetic data and the previous compatible application. Check that the old Web client works against the new API, pending work has a compatible reader and the confirmed quota fix remains protected. Document any forward-only step before release.
- [ ] **7.3.4** Complete the evidence log and record remaining operational risks. Mark the plan completed only after the verified revision passes. Prepare one review summary listing behavioral changes, performance results and rollback order. Keep publication, merge and deployment under the separately authorized delivery workflow.

**Exit** · Every original and added operation has one accountable path. Checks reject the known violations. No unapproved compatibility changes remain. A clean checkout and a previous client can use the final build.

**Rollback** · Retain proven correctness fixes. Revert client adoption before removing server additions. Restore compatible readers before enabling writes or replaying queued work. Pause on tenant leakage, credential exposure, lost effects or destructive cleanup.

## Coverage ledger

These are baseline counts, never handler quotas. A validated direct path is a successful outcome.

| Module | Published operations | Other HTTP features | Handler file beside action | Accounted for in |
| --- | ---: | ---: | ---: | --- |
| Identity | 109 | 0 | 3 | 2 and 5 |
| Branding | 3 | 0 | 0 | 3 |
| Storage | 18 | 2 | 10 | 4 |
| Notifications | 19 | 0 | 14 | 4 |
| Inquiries | 7 | 0 | 7 | 6 |
| **Original total** | **156** | **2** | **34** | **158 actions** |

The two signed storage routes are hidden from OpenAPI. Protocol and development adapters are tracked separately. The six Notifications folders without HTTP actions and the event and job catalogues also require review. Two proposed summary operations would bring the published count to 158 and the ordinary action total to 160 if there is no independent change on main.

For each inventory row record `operation → entry → owner → decision → effects → test → keep/change rationale → revision`. Use explicit “none” for a projection without a domain decision. Trace shared requests to their actual owner. In particular, Storage download and notification type settings deliberately reuse another request. Treat inferred ownership as unverified until the action and registration agree.

## Verification matrix

Run from the repository root using the [developer guide](../../../docs/getting-started/developer-guide.md) and [test guide](../../../docs/development/testing.md). Restore first. Record actual results against the tested commit. Prior PR results are baseline evidence only.

### Baseline and every code batch

```sh
dotnet restore api/Wallow.slnx
pnpm install --frozen-lockfile
python3 scripts/wallow-navigate.py check
python3 -B -m unittest discover -s scripts/ci -p 'test_wallow_navigate.py'
Configuration=Release ./scripts/run-tests.sh arch
git diff --check
```

### Select by changed area

Use the checks that match each step. In 1 run architecture, navigation and docs. In 2 and 5 add Identity, API integration, cross-tenant and authentication journeys. In 3 and 4 add the affected module suites, API integration and cross-tenant runs. In 6 include Inquiries, API integration, cross-tenant, generation and Web tests. In 7 run the full matrix on the integrated revision.

| Area | Required evidence |
| --- | --- |
| Module behavior | Run `./scripts/run-tests.sh identity`, `branding`, `storage`, `notifications` or `inquiries` with the matching shorthand. Test policy outcomes without I/O and HTTP behavior at the edge. |
| Persistence, handlers and composition | Run `./scripts/run-tests.sh api integration` against disposable Docker. Include `HandlerCodegenTests`, `MultipleHandlerSeparationTests`, `EventCatalogIntegrationTests` and the changed journeys. |
| Identity authority and persistence | Run `./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`. The Identity shorthand only selects the fast project. |
| Tenant boundaries | Run `dotnet test api/Wallow.slnx -c Release --no-restore --filter "Category=CrossTenant"`. Verify discovery is nonempty. These cases overlap other suites. |
| SDK and Web | Follow [package instructions](../../../packages/AGENTS.md) to regenerate the SDK and API errors together. Review generated changes, then run `pnpm check:generated` and `pnpm check`. |
| Guides and agent tooling | Run `python3 scripts/ci/docs_check.py`. For published guide changes also build and check the rendered documentation as described in [docs instructions](../../AGENTS.md). |
| Before delivery | Use the [documentation review procedure](../../../CONTRIBUTING.md#documentation-review-before-pushing) for the exact outgoing range. Record reviewed paths, example checks, and unresolved limits. |

### Integrated acceptance

```sh
dotnet build api/Wallow.slnx --configuration Release --no-restore
dotnet format api/Wallow.slnx --verify-no-changes --no-restore
Configuration=Release ./scripts/run-tests.sh all
dotnet test api/Wallow.slnx -c Release --no-restore --filter "Category=CrossTenant"
pnpm check
./scripts/e2e.sh
python3 scripts/ci/docs_check.py
python3 scripts/wallow-navigate.py check
```

Use the [browser prerequisites](../../../docs/development/testing-e2e.md). Include a supported external relying party and an upgrade and rollback rehearsal. The combined .NET run does not replace browser tests. Record any opt-in external telemetry fixture that remains unavailable. Verify the required GitHub check on the exact integration head when delivery is authorized.

## Evidence log

Fill one row per step as work proceeds. Use synthetic identifiers and redact all sensitive values. A keep decision requires a link to the retained behavior and its proof. A failed or skipped required check leaves the step open.

| Step | Revision and changed paths | Behavior or keep decision | Verification and evidence | Rollback and open risks |
| --- | --- | --- | --- | --- |
| Baseline | `dbf6fb03` | Original five runtimes | [Prior green PR run](https://github.com/bc-solutions-coder/wallow/actions/runs/52975006023) · reproduce in 1.1 | Preserve this compatibility baseline |

## Deferred work

Finbuckle and tenant schema changes remain independent. Leave any provider evaluation for a separate proposal. Retiring the original list APIs, general HTTP replay caching and adopting a new dispatch framework are outside this implementation. If clients need safe retries for independent submissions, design a dedicated replay contract with caller scope, expiry and payload matching. The current outbox covers an existing transaction and cannot deduplicate a new HTTP command.
