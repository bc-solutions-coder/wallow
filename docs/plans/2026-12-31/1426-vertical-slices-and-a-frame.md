**status: completed**

# Consistent vertical slices and A-Frame workflows in Wallow

**Completed all seven phases, 23 steps and 75 tasks.** [Implementation](https://github.com/bc-solutions-coder/wallow/commit/c2bcd3bd5558b66969bddef42b534919025c2b21) · [Verification record](#verification-record) · [PR #476](https://github.com/bc-solutions-coder/wallow/pull/476)

The goal is for a developer or agent to find an operation, identify the code that decides its outcome and change it safely from one example. Keep the five-module monolith. Make the operation folder the starting point, the business rule independently testable and the effects explicit.

**Starting revision** · [Wallow after #455](https://github.com/bc-solutions-coder/wallow/commit/dbf6fb03da36d1f59e7f5dc8c2b31f3c9ebd490a). This plan follows the [completed transition](../2026-12-30/2115-architecture-transition.md). It covers backend structure, tests, supporting tools, one additive inquiry API change and its consumers. **Finbuckle is a separate project.** Keep the existing tenant provider, resolution order, query filters and message propagation throughout. No provider packages, dual resolution or tenant data migration belong here.

**Scope** · 7 phases, 23 steps and 75 tasks. The [coordinator handoff](#coordinator-handoff) records the assignments and dependencies. Concurrency tests cover API key quotas. The Branding write workflow demonstrates the extraction pattern. Existing Inquiries writes remain the reference.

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

Use one integration branch with small, reversible commits per step. Prepare one final PR into `main` for a separately authorized publish. Keep the application runnable after each phase. A phase is complete when all its tasks and its exit checks pass. For every step record the revision, commands, result, behavior or data changes and rollback point in the [evidence log](#evidence-log). Check off only verified work. If an investigation justifies leaving code intact, record the evidence instead of adding a wrapper.

## Coordinator handoff

**Implementation** · See the [step evidence](#evidence-log) and [verification record](#verification-record). Unchecked tasks await integrated evidence. The original assignment follows. Give 1.1 to the verification lead. Ask for the actual base SHA, a clean baseline run, an action and background-work inventory, the redacted contract snapshots and the supported configuration matrix. The coordinator verifies these before dispatching 1.2 and 1.3. No other implementation work is ready at kickoff.

**People** · Name one coordinator, a platform lead, a feature lead and a verification lead. Roles can rotate. The second role in each row reviews the first role’s work. With a small team serialize overlapping assignments. The coordinator owns the integration branch, plan checkboxes, decisions, evidence, CI workflow files, shared architecture fixtures, OpenAPI and both generated trees. Give a single writer a temporary claim on any shared file. Other workers submit focused changes against the named integration revision.

**Schedule** · A dependency such as P1 requires coordinator acceptance of that phase’s exit evidence. A numeric dependency means that step was integrated and reviewed. Commas mean all prerequisites. Each row is assignable. Read the detailed tasks under its step. The status column starts unclaimed. Replace it with assignee, reviewer, state and a link to the evidence row on assignment. Reassign the reviewer if the same person holds both roles.

| Step | Owner / reviewer | Needs | Return before acceptance | State |
| --- | --- | --- | --- | --- |
| 1.1 | Verification / Coordinator | Start | SHA, inventory, baseline and compatibility snapshots | Accepted |
| 1.2 | Platform / Feature | 1.1 | Four examples and navigator fixtures | Accepted |
| 1.3 | Verification / Platform | 1.1 | Failing and passing fixtures, current exceptions | Accepted |
| 2.1 | Verification / Feature | P1 | HTTP race harness, baseline results and control cases | Accepted |
| 2.2 | Feature / Verification | 2.1 | Quota transaction proof and safe rollback | Accepted |
| 2.3 | Feature / Platform | 2.2 | One production catalog path, query count and SDK comparison | Accepted |
| 3.1 | Feature / Verification | P1 | Branding contract and failure matrix | Accepted |
| 3.2 | Platform / Feature | 3.1 | Coordinator, policy table and PostgreSQL failure proof | Accepted |
| 3.3 | Platform / Verification | 3.2 | Upload, delete, cache and stale-reader evidence | Accepted |
| 4.1 | Platform / Verification | P3 | Twenty actions, signed URL tests and sweep proof | Accepted |
| 4.2 | Verification / Platform | P3 | Nineteen actions and six additional feature dispositions | Accepted |
| 4.3 | Platform / Verification | 4.1, 4.2 | Receiver matrix, job identities and recovery tests | Accepted |
| 5.1 | Feature / Verification | P2, P3 | Twenty actions and retirement of the Roles exception | Accepted |
| 5.2 | Feature / Platform | 5.1 | Fifty-one actions with evidence per resource group | Accepted |
| 5.3 | Feature / Verification | 5.2 | Thirty-four actions with authentication journeys | Accepted |
| 5.4 | Verification / Feature | 5.3 | Identity reconciliation and adapter tests | Accepted |
| 6.1 | Platform / Verification | P4 | Seven existing flows and reproducible measurements | Accepted |
| 6.2 | Coordinator / Platform | 6.1 | Two reviewed contracts, authorization and cursor examples | Accepted |
| 6.3 | Platform / Verification | 6.2 | Bounded PostgreSQL queries and measured comparison | Accepted |
| 6.4 | Feature / Coordinator | 6.3 | SDK diff, compatibility and Web tests | Accepted |
| 7.1 | Verification / Platform | P2, P3, P4, P5, P6 | Coverage reconciliation and local workflow proof | Accepted |
| 7.2 | Platform / Feature | 7.1 | Guide and clean-checkout exercise | Accepted |
| 7.3 | Coordinator / Verification | 7.2 | Integrated acceptance, rollback evidence and review handoff | Accepted |

**Dispatch order** · After phase 1, start 2.1 and 3.1 independently. When 3 passes, Storage and Notifications can start. Identity can continue after 2 and 3. After 4, Inquiries can proceed alongside remaining Identity work. Coordinate the shared client and registration files across 5 and 6. Verification owns the cross-module run on the combined tip. On a single worker, follow numerical order.

**Keep assignments small** · Split each high-volume step by resource and behavior, with one evidence entry per batch. In 5.2 use Organizations (26, split into directory and settings, membership and lifecycle), Invitations (5), Clients (6) and OrganizationClients (14). In 5.3 use Account (20, split by journey), Mfa (9) and consent and sessions (5). Give each original action exactly one primary batch. Reviewers can test adjacent operations without claiming ownership. Roll up the counts before accepting the parent step.

**Claim and integrate**

1. The coordinator reconciles the pinned baseline against current main. Preserve later changes. Use one integration branch with separate worktrees for parallel writers. Record the start SHA, permitted paths, fixtures, author, reviewer, dependencies and expected proof. A full solution run and generation share one writer and isolated test resources.
2. A worker returns the packet below. Keep each change reversible. Run the relevant checks on the worker tip. Report blockers immediately with a failing example, owner, dependencies affected and the smallest decision needed. Continue independent work. Stop affected work for lost data, tenant or credential exposure, unapproved contract change or an incompatible reader.
3. The reviewer checks behavior, path ownership, tests and rollback. The coordinator checks overlap and integrates into the local branch, then reruns affected checks on its new tip. Reopen a step if a later change invalidates its proof. Resolve conflicts by rechecking behavior against both parents. Avoid overwriting another worker’s evidence.
4. Move through Waiting → Ready → In progress → Review → Accepted. A blocked item retains its owner and reason. Only the coordinator accepts a step and checks its tasks after the evidence is complete. A phase passes only when every step is accepted, its exit criteria are proven and its rollback point is known. After interruption, reconcile the branch and open claims before taking the first ready step.

```text
Step / batch, assignee, reviewer, prerequisite evidence
Base SHA, worker tip, owned paths, affected operation IDs
Behavior before and after, kept paths and rationale, compatibility deltas
Commands, exit codes, counts, skipped cases, sanitized evidence location
Open concerns, next decision and owner, rollback revision and data precautions
Reviewer result, integration SHA, rechecks, coordinator decision
```

The committed plan and evidence log are authoritative. The optional browser tracker and CSVs are working copies. Workers send individual packets, never whole-board replacements. One coordinator reconciles them, exports a backup at each gate and records the next ready assignments. This document grants no authority for external actions.

**Characterization and repair** · A reproduced pre-existing defect can satisfy a characterization step when its evidence names the owner, reproducer, expected behavior and blocking repair gate. In 1.1 assign existing flag failures to 3.3 or 4.3 and require a passing regression there and at P7. In 2.1 record the failing race on a disposable revision and integrate its regression alongside the fix in 2.2. Likewise, pair any red 3.1 regression with its repair in 3.2 or 3.3. Never merge a knowingly red intermediate implementation. An unavailable fixture is still a blocker. No characterization exception can waive a repair or final acceptance.

## The implementation standard

**Vertical slice** means everything specific to an operation starts under its feature folder. **A-Frame** means the coordinator loads facts from infrastructure, calls a decision that works on values or domain objects, then commits the resulting changes and effects. A read with no decision may end at the projection. Reusable invariants stay on the aggregate or a narrowly named policy inside the owning module.

| Choose by behavior | Production path | Example and proof |
| --- | --- | --- |
| Simple read or thin adapter | Action → existing owner → HTTP response | `Users/GetUsers` calls one query service. Test tenant, permission and response mapping. |
| Query with its own data shape | Action → query → one handler → private context or query service → projection | `GetInquiries`. Exercise translated PostgreSQL queries and data bounds. |
| Write with decisions or multiple effects | Action → one coordinator → policy or aggregate → explicit persistence and effects | `UpdateInquiryStatus`. Test state transitions separately from concurrency and commit behavior. |
| Independent reaction | Committed fact → registered consumer → consumer-owned effect | `InquiryStatusChangedEvent`. Test delivery, tenant restoration and sibling failure. |

A coordinator can be a Wolverine handler or a feature-local class called directly. Keep an existing single service call when it already owns the workflow. Prefer Wolverine for a named request with pipeline behavior or an existing message boundary. Prefer a local class when handling a request stream, secret or protocol-specific resource. Do not add a forwarding handler to meet a count. A handler must never invoke another handler inline, including through helpers. Extract a shared service or domain rule where two operations genuinely need it.

**Proposed placement** · Paths are relative to `api/src/Modules/{Name}/Wallow.{Name}/`. Names marked “proposed” are design examples. Keep established namespaces, routes, handler identities and contract names where compatibility depends on them. New value-only policies live in the feature folder under `Wallow.{Name}.Domain.Policies.{Operation}` so the existing domain scan applies. Scoped coordinators use the Application namespace, transport-free inputs and an explicit method such as `ExecuteAsync`. Reserve `Handle` and `HandleAsync` for intended message handlers. Verify scoped services resolve through production registrations.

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

- [x] **1.1.1** Record the remote main SHA and integration tip separately. Reconcile drift from `dbf6fb03`. Capture clean status, SDK pins, Docker/Compose, browser and disposable database readiness. Run the architecture and navigation checks. The reviewed baseline was 324 architecture tests and 156 published operations. Explain every change. Save any unrelated failing baseline with a reproducer, owner and impact before evaluating a new failure.
- [x] **1.1.2** Use separate ledgers for HTTP actions, non-HTTP work and proposed additions. Record the stable action key, operation ID, route, effective policy, entry file, first call, decision and effect owners and behavioral test. Record runtime registration, trigger, flags and receivers for non-HTTP work. Reconcile counts with the coverage ledger. The supplied inventory contains source hints to verify, never automatic sign-off.
- [x] **1.1.3** Snapshot OpenAPI, generated SDK and API errors, active event topology, existing migrations, job type names and supported toggle combinations. Use synthetic fixtures for two tenants, an owner in both, a service account, a denied caller and optional Notifications disabled. Never store credentials in evidence.

**Configuration matrix for 1.1, 3.3, 4.3 and 7.3** · With [documented flag semantics](../../getting-started/configuration.md), exercise all modules enabled, each optional module off individually and Identity alone. Include missing flags (off) and an invalid boolean (startup failure). Check enabled routes, OpenAPI, handler chains and recurring work against the actual host. Confirm migration ownership is unchanged. Exercise Identity authorize context with Branding off, and client branding with Storage off. A surviving route must have defined behavior. For unresolved DI or a 500, record the failure at P1, document the supported fallback with its owner and require a passing regression at the affected repair gate. Do not silently enable another module to make the test pass.

### 1.2 · Make the decision rules easy to use

- [x] **1.2.1** Add the four choices above to the [module guide](../../../docs/architecture/module-creation.md). Give one working path and one test path per choice. Explain the explicit exceptions for shared commands, direct reads, signed streams and OpenIddict.
- [x] **1.2.2** Extend [wallow-navigate.py](../../../scripts/wallow-navigate.py) to report the action’s actual call, request type when visible, handler or service candidate, tests and unresolved references. Separate name matches from proven dispatch. Keep lookup offline and deterministic. Handle partial classes, static and instance handlers and shared requests.
- [x] **1.2.3** Add fixtures to `scripts/ci/test_wallow_navigate.py` covering ScopesList, API key creation, presigned download, notification type preferences, a missing owner and a misleading same-folder handler. Retain all prior route checks.

### 1.3 · Add architecture checks before moving behavior

- [x] **1.3.1** In `api/tests/Wallow.Architecture.Tests` scan every project under `api/src/Shared`. Normalize relative references and inspect compiled dependencies. Reject references back to business modules or Wallow hosts. Include a failing synthetic project, a valid shared reference and a newly discovered project. Seven shared projects currently qualify.
- [x] **1.3.2** Use the domain namespace to identify pure policies. A `Policy` filename is insufficient. Repository-backed `ClientAccessPolicy` is a coordinator. Reject EF, messaging and HTTP dependencies in decisions and direct EF in actions. The baseline [RolesController.GetRoles](../../../api/src/Modules/Identity/Wallow.Identity/Features/Roles/GetRoles/RolesController.GetRoles.cs) already calls EF. Allow only this exact method temporarily, fail on new or stale exceptions and remove it in 5.1.1. Keep the two existing ASP.NET Identity base type allowances. Add bad dependency, valid coordinator and empty-scan fixtures.
- [x] **1.3.3** Build an advisory Roslyn check for a colocated request that an action bypasses while duplicating the handler’s repository call. Include a genuinely used local request, shared-query reuse, a plain service read and a duplicate. Report actionable paths. Keep uncertain dynamic calls advisory. Ensure a matching test file alone cannot satisfy the review. Exercise the actual HTTP path against the owner and assert its result. Keep a direct read with no request valid.
- [x] **1.3.4** Preserve [handler isolation](../../../api/tests/Wallow.Architecture.Tests/HandlerIsolationTests.cs), one handler per request, valid multi-consumer events, test ownership and deny-by-default checks. Classify findings as keep, consolidate, extract or investigate. Record an owner and removal condition for each temporary exception.

**Exit** · Baseline reproduced, all 158 original actions indexed for review, fixtures prove the new checks catch violations and existing runtime behavior is untouched.

**Rollback** · Revert a faulty new check or navigation change in isolation. Retain the baseline and the existing CI gates.

## Phase 2 · Prove the pattern in Identity

**Outcome** · Four actions have one clear owner each. The per-user API key limit holds across organizations. The suspected race remains a hypothesis until tested.

### 2.1 · Characterize API key creation and quota enforcement

- [x] **2.1.1** Trace [CreateApiKey](../../../api/src/Modules/Identity/Wallow.Identity/Features/ApiKeys/CreateApiKey/ApiKeysController.CreateApiKey.cs), `ApiKeyService`, `ApiKeyRepository` and every issuance entry. Capture the existing validation order, permission and tenant failures, service-account restrictions, public error codes, 201 response and Location.
- [x] **2.1.2** Reproduce at the authenticated HTTP edge with the [existing HTTP fixture](../../../api/tests/Wallow.Api.Tests/Integration/Inquiries/InquiryApiKeyTests.cs) and two independent scopes competing for one slot. Use the same owner in one and two organizations and a different-owner control. Coordinate before acquiring the lock, with a deadline. Force both legacy reads to observe the old count via a test-only seam if needed. A direct service test alone misses the current controller check. Report inconclusive runs honestly.
- [x] **2.1.3** Extend [ApiKeyLifecycleTests](../../../api/tests/Modules/Identity/Wallow.Identity.IntegrationTests/ApiKeys/ApiKeyLifecycleTests.cs) at the service boundary. Verify revoked and expired keys, expiry at the clock boundary, a valid owner ID with no corresponding user row, different owners and the owner-wide count across tenants. Confirm no other tenant’s row data escapes. Preserve existing credential use and revocation behavior.

### 2.2 · Give one component responsibility for issuance

- [x] **2.2.1** Move rules for permitted scopes and quota outcomes into a value-based policy. Keep request binding, claims extraction, authentication and HTTP mapping at the edge. Resolve service-account permissions through the existing validator. Pass only the needed facts into the decision.
- [x] **2.2.2** Add the feature-local workflow described above. Reuse the existing key service for credential creation. Replace independent controller count and insert calls with one authoritative issuance operation. Keep quota validation and insertion under the same persistence owner even if another component calls the service. Keep the configured `ApiKeys:MaxPerUser` default and expiry semantics.
- [x] **2.2.3** Demonstrate a shared serialization boundary on every issuance path. If absent, take a stable transaction-scoped lock by owner across organizations before counting and inserting. A row lock protects nothing when that row is missing. Support the owner-ID-only fixture or document and test an explicitly agreed rejection. Use one EF execution strategy around lock, fresh count, insert and commit verification. Check cancellation, rollback and unrelated owners. Retain any proven existing guarantee.
- [x] **2.2.4** Prove one 201 and one `ApiKeys.LimitReached` result when one slot remains, distinct from `CreateFailed`. Exercise HTTP and direct issuance under retries and ambiguous commits. Reuse the same issuance identity within an attempt and verify durable state before retry. Never reissue blindly or put the secret in logs, caches or events. Check list, revoke, scoped-key and bearer journeys.

### 2.3 · Remove ambiguity from ScopesList

- [x] **2.3.1** Trace [ScopesController.List](../../../api/src/Modules/Identity/Wallow.Identity/Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs) and `GetApiScopesHandler`. Both call the repository and use `ApiScopeDto.From`. Confirm the handler’s actual callers, queued messages, exported consumers and registration before removing anything.
- [x] **2.3.2** Prefer the direct query for an HTTP-only catalog. Remove the redundant request and handler only after confirming safe retirement. If another caller needs them, dispatch the existing request once or share one query owner and keep any required compatibility adapter. Consolidate assertions onto the surviving behavior.
- [x] **2.3.3** Assert one catalog query, unchanged global scope metadata and ordering, blank, omitted, valid and unknown category handling, 401 and missing `ScopeRead` denial. Verify `ScopesList`, generated functions, the Web client registration form and the navigator agree. No new database migration.

**Exit** · Three API key actions and the scope read have verified owners. The PostgreSQL quota test passes across tenants. No duplicate scope workflow, new grants, secret exposure or SDK diff.

**Rollback** · Separate issuance correctness from code movement. Drain old issuers or pause issuance during mixed-version rollout. Before re-enabling writes on rollback, prove the previous reader also enforces the quota or retain the fix. Restore the old scope action and its request together if compatibility breaks.

## Phase 3 · Extract the Branding workflow

**Outcome** · All three Branding actions have explicit owners. Recovery no longer depends on constructing an MVC controller.

### 3.1 · Capture the observable contract

- [x] **3.1.1** Trace `GetBranding`, [UpsertBranding](../../../api/src/Modules/Branding/Wallow.Branding/Features/UpsertBranding/OrganizationClientBrandingController.UpsertBranding.cs) and `DeleteLogo`. Record owner and organization checks, reserved names, file restrictions, omitted fields, JSON normalization, response shapes and event payloads. Keep organization branding in Identity distinct from client branding.
- [x] **3.1.2** Run `./scripts/run-tests.sh branding all` before and after extraction. [LogoWriteTests](../../../api/tests/Modules/Branding/Wallow.Branding.Tests/Features/UpsertBranding/LogoWriteTests.cs) uses PostgreSQL with substituted storage and outbox. Cover authorization, file rejection, partial upload, registration conflicts, concurrent replacement, deletion and uncertain commit. Record which tests cross the real delivery boundary.

### 3.2 · Split decisions from I/O

- [x] **3.2.1** Keep multipart binding, HTTP errors and caller context in the action. Move orchestration to proposed `Features/UpsertBranding/UpsertBrandingWorkflow.cs`. Pass validated input, a bounded stream or storage abstraction and the resolved owner. Keep request streams inside the request lifetime.
- [x] **3.2.2** Keep legal updates on `ClientBranding`. Define a small policy that decides which object, if any, can be removed given the previous, candidate, displaced and confirmed current keys. Test its decision table without files, DB or HTTP. Unknown ownership means retain and reconcile.
- [x] **3.2.3** Keep the existing save-and-publish transaction and one retry against the registration winner. After failure, re-read the primary with an independent bounded timeout even if HTTP is canceled. Always evict local cache in the recovery path. Only delete proven displaced keys. Leave unknown keys for Branding reconciliation. Storage’s orphan sweep excludes `client-logos/`.

### 3.3 · Reuse the safe behavior and verify it

- [x] **3.3.1** Apply the same policy to `DeleteLogo` without calling the upsert handler. Share a module-local helper only where both operations require identical rules. Keep `GetBranding` as a thin read through its existing cache owner.
- [x] **3.3.2** Run two real PostgreSQL writers and a durable outbox case with a failed post-commit flush. Verify the winner stays readable, canceled requests cannot delete a live object, the fact recovers, and an inconclusive reread retains both keys. Check two cache instances and a frequently used signed URL past expiry. Record freshness bounds and remediate any confirmed invalid URL or stale access. Check the flag matrix and the catalog’s mapper plus `SaveChangesAndPublishAsync` detection after extraction.

**Exit** · All three paths pass the original and new failure cases. No controller performs storage compensation or database retry decisions. The latest committed logo remains readable.

**Rollback** · Restore the previous workflow as one unit. Keep both uncertain keys until the committed reference is known. Never delete an object solely because a request timed out.

## Phase 4 · Apply the standard to Storage, Notifications and messages

**Outcome** · All 39 HTTP actions and the additional message-only features in these modules have one production path each. Delivery contracts survive the changes.

### 4.1 · Review all 20 Storage actions

- [x] **4.1.1** Review bucket, file, tenant and user settings reads. Keep direct service calls when they fully own the behavior. Move substantial query logic to the operation folder. Preserve filters, paging, permission checks, stream lifetime and missing-object responses.
- [x] **4.1.2** Treat `GetUploadPresignedUrlQuery` as a write because it saves a `PendingValidation` reservation before signing. Preserve its contract. Test direct upload and reservation against the same byte quota, signing failure after save, expiry, duplicate completion, abandonment, delete and a late completion overlapping the sweep. Expiry alone does not release the reservation. Verify settings, buckets and file writes and preserve the original committed object on failure.
- [x] **4.1.3** Document `Download` as a deliberate consumer of `GetPresignedUrlQuery`. Keep the redirect and the two signed `LocalStorageController` actions distinct. Verify valid and invalid signatures, expiry, wrong method, content type, stream disposal and the two actions’ exclusion from the SDK.
- [x] **4.1.4** Keep `UploadFileCommand` in its existing contract and confirm exactly one registered handler. Exercise module toggles, storage-provider failure and the Branding consumer. Verify no direct dependency on another runtime.

### 4.2 · Review all 19 Notifications actions and six non-HTTP feature folders

- [x] **4.2.1** Trace inbox, unread-count, read-state, preference and device actions. Exercise different users and tenants, preference suppression and repeated requests. Keep `SetNotificationTypeEnabled` routed through `SetChannelEnabledCommand` with its existing notification type.
- [x] **4.2.2** Review push configuration, public key reads, rotation, retirement and delivery. Keep configuration and provider access out of decision code. Preserve key visibility rules, activation boundaries, provider errors, retries and existing payloads.
- [x] **4.2.3** Classify `ArchiveNotification`, `DeliverPush`, `GetChannelPreferences`, `GetEmailPreferences`, `SetChannelPreference` and `UpdateEmailPreferences` by real invocation or retained compatibility. Check handlers declared in request files. Look for jobs and queued envelopes before removing an apparently unused type.

### 4.3 · Verify contract and delivery ownership

- [x] **4.3.1** Compare the [public catalog tests](../../../api/tests/Wallow.Architecture.Tests/PublicEventCatalogTests.cs) and `EventCatalogIntegrationTests` to registered producers and consumers. The snapshot has 47 public declarations, including four declaration-only types and nine published without a consumer. Preserve intentional states. Record the reason for any delta. Verify tenant and user settings cache invalidation, EmailVerified linking, Branding registration and deletion, and organization cleanup. Keep flags and expected recipients explicit.
- [x] **4.3.2** Trace the three Inquiries facts through their mappers, `InquiryEventWriter`, the outbox, tenant restoration and [durable delivery registration](../../../api/src/Modules/Notifications/Wallow.Notifications/Registration/NotificationDeliveryExtensions.cs). Expect three submission, two status and three comment handlers with Notifications enabled. Confirm independent queues and stable event IDs.
- [x] **4.3.3** Exercise a failed email sibling, duplicate delivery, producer loss after commit, replay, Notifications disabled, tenant mismatch, internal comments, recipient preferences and SSE reconnection. Assert external calls only where allowed. Record residual duplicate-mail risk when provider acknowledgement is lost.
- [x] **4.3.4** Cover all six recurring jobs in `Wallow.Api/Program.cs`, Identity telemetry reconciliation and service-account tracking, shared settings handlers, the SSE subscriber, `/events` and `/hubs/realtime`. Include their flag conditions, serialized identities, authorization, tenant restoration, cancellation and retries. Check expected host, shared and enabled module handlers against the runtime graph and dispatch representative messages. Compiling only discovered handlers can miss an omitted receiver.

**Exit** · Storage 20/20 and Notifications 19/19 reviewed. All six non-HTTP folders and the job and event inventory have a disposition. Public integration contracts, active recipients and module toggles have behavior-level evidence.

**Rollback** · Revert each producer or receiver change with its registration. Keep old consumers available for queued work. Reconcile uncertain effects before replay and preserve durable records.

## Phase 5 · Finish the remaining Identity operations

**Outcome** · All 109 ordinary Identity actions have one predictable execution path. Phase 2 covered four. This phase accounts for the remaining 105 and checks the special adapters separately.

Process one resource at a time. For each action trace the controller root, feature file and live service or message. Keep a thin adapter, consolidate duplicate paths or extract the smallest coherent decision and coordinator. Move tests with behavior. Do not independently implement a rule already owned by an Identity service.

### 5.1 · Low-risk reads and configuration · 20 actions

- [x] **5.1.1** Users (8), Roles (2) and Me (1). Move `RolesController.GetRoles` projection and EF materialization to one scoped query owner. Delete the temporary 1.3.2 exception in the same commit. Prove one DB read, global role names, `RolesRead`, denial and unchanged SDK. Preserve global user directory versus tenant-scoped roles. Test paging, status, assignment and revocation across two tenants.
- [x] **5.1.2** Review IdentitySettings (7). Separate validation and override precedence from repository and cache access. Test tenant defaults, user overrides, removal, cross-tenant access and cache invalidation.
- [x] **5.1.3** Review Setup (2). Retain the two existing handlers, anonymous status constraints and first-admin bootstrap safeguards. Exercise concurrent initialization and prove setup closes when an eligible administrator exists.

### 5.2 · Organization and client lifecycle · 51 actions

- [x] **5.2.1** Split Organizations (26) into directory and settings, membership decisions, and lifecycle and branding changes. Reuse `LastOwnerGuard` and existing access policies. Test conflicting member decisions, last-owner protection, role visibility, suspension, restore and session effects.
- [x] **5.2.2** Review Invitations (5). Separate expiry, membership and authorization decisions from token handling, writes and notification delivery. Test concurrent acceptance, already-used invitations, wrong tenant, cancellation and failed mail.
- [x] **5.2.3** Review Clients (6) and OrganizationClients (14) in small batches. Keep client registration, suspension, secret rotation and observability workflows with their current service owner. Exercise ownership, repeated transitions, display-name synchronization and credential disclosure rules. Confirm Branding interacts through the public seam.

### 5.3 · Authentication and user sessions · 34 actions

- [x] **5.3.1** Process Account (20) by registration and account recovery, sign-in and passwordless flows, external-provider callbacks, then logout. Leave cookie, redirect, challenge and validation semantics at the protocol edge. Keep decision code free of MVC and provider clients. Exercise success, rejection, expiration and replay.
- [x] **5.3.2** Process Mfa (9) with the existing services for enrollment, challenge, recovery, lockout and administrative reset. Preserve rate limits, token lifetime and audit behavior. Verify no secret enters an event, log or new response field.
- [x] **5.3.3** Process AuthorizeContext (1), MeAuthorizations (2) and Session (2). Keep consent and revocation decisions explicit. Verify withdrawn consent invalidates access, session revocation cannot affect a different tenant and forward and back-channel logout still work.

### 5.4 · Prove the protocol boundary and close Identity

- [x] **5.4.1** Check the seven methods in [IdentityAdapterTests](../../../api/tests/Wallow.Architecture.Tests/Modules/IdentityAdapterTests.cs), including both Userinfo verbs and the development-only test action. Keep these outside ordinary feature counting. Exercise discovery, authorize, token, userinfo and logout over HTTP, including denied flows and production exclusion of test support.
- [x] **5.4.2** Run the Identity integration project, handler compilation, cross-tenant tests and Auth, Web and external-client journeys. Compare established authorization metadata, logout frames, cookie behavior, API key validation and token claims. Record a pass or blocker per journey.
- [x] **5.4.3** Reconcile 4 + 20 + 51 + 34 = 109 actions with navigation output. Check the known direct, dispatched and shared paths. Remove orphaned helpers only after verifying inbound callers, generated clients, plugin use and persisted type names.

**Exit** · Every Identity action has a tested owner and a recorded disposition. All protocol adapters remain explicit. No route, grant, generated client, job name or authentication behavior changes.

**Rollback** · Revert a resource batch and its registrations together. Retain a compatible session and job reader. Stop on token, logout or tenant regressions before proceeding to the next batch.

## Phase 6 · Complete Inquiries and introduce bounded reads

**Outcome** · The seven existing inquiry behaviors remain compatible. The Web dashboard can load a bounded page, and both tenant and submitter audiences have an additive summary API.

### 6.1 · Verify the reference slices and measure the baseline

- [x] **6.1.1** Review all seven folders under [Inquiries Features](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Features). Check permissions and visibility on detail and comments. Verify the three write paths still produce exactly the intended fact. Keep the original status row lock, tenant predicate, retry verification and writer behavior unless a proven defect requires change.
- [x] **6.1.2** Re-run transition, invalid input, competing writer, lost acknowledgement, producer recovery and optional Notifications tests. Keep the transition matrix independent of HTTP and database work. Confirm unrecognized legacy status filters, missing resources, repeated transitions and public versus internal comment handling.
- [x] **6.1.3** Measure the current `GetInquiries` and `GetSubmittedInquiries` queries on disposable PostgreSQL with small and large synthetic tenants. Include equal creation times, a selective status filter and long messages. Record fixture sizes, SQL, plans, database calls, row and byte counts and repeated warm request p50/p95 on the same machine. Use fixed seeds and the same runner. Start with 25 and 10,000 rows, five warm-ups and 30 measured requests per case. Save distribution, query plans and payload sizes. Repeat unexpected results and require a written disposition on regressions before acceptance.

### 6.2 · Design a compatible read contract

- [x] **6.2.1** Keep `GET /v1/inquiries` and `GET /v1/inquiries/submitted` returning their existing arrays. Propose `GET /v1/inquiries/summaries` and `GET /v1/inquiries/submitted/summaries` in new `GetInquirySummaries` and `GetSubmittedInquirySummaries` feature folders. Verify route precedence, unique operation IDs and generated names before wiring consumers. Approve the proposed additive schema, route names, sample responses and permission matrix before implementation. Any removal, route collision or other public delta blocks integration pending resolution.
- [x] **6.2.2** Use a response with `items` and nullable `nextCursor`. Select ID, name, company, status and creation time only. Exclude message, email, phone, submitter ID and IP. Start with a page size of 25 and a maximum of 100. Return a documented validation problem for invalid limits or invalid cursors. Keep these proposed defaults explicit in the new OpenAPI examples.
- [x] **6.2.3** Require `InquiriesRead` for the tenant list. Preserve status filtering there. Derive submitter identity from the current caller and return an empty page for service accounts or missing user IDs, consistent with the existing submitted list. Apply tenant, submitter and status constraints on every page regardless of cursor input.
- [x] **6.2.4** Use an opaque versioned cursor bound to audience, tenant, resolved caller and normalized filters. Use a purpose-specific protector through the shared Data Protection registration. Avoid a dependency on the Identity runtime. Set and document expiry and validation behavior. Exercise cross-replica continuation, key rotation, expired, altered and context-mismatched cursors. Reauthorize every page. Document live-list behavior under status changes.

### 6.3 · Build and test the projections

- [x] **6.3.1** Build both partial HTTP actions, bind limit, cursor and supported filters, declare permissions and response metadata, then dispatch one local query to one handler per operation. Verify both allowed and denied requests over HTTP. Share the small summary projection and paging predicate inside Inquiries. Use no tracking, order by `CreatedAt DESC, Id DESC`, seek past the exact last returned pair and request `limit + 1`. Use the extra row only to detect a next page. Avoid a total count.
- [x] **6.3.2** Prove provider-side filtering, sorting and limiting with the actual strongly typed ID converter and PostgreSQL timestamp precision. Verify the key comparison translates before relying on it. Fail tests on client-side paging, per-row fetches or loading detail columns.
- [x] **6.3.3** Exercise first, middle, last and empty pages, exact multiples, identical timestamps, insertion between requests, malformed and mismatched cursors, status changes and a second tenant. A stable fixture must yield each expected ID exactly once. Assert one bounded list query after authorization and no more than the requested number of items. Check zero detail fetches, at most `limit + 1` candidate rows returned by SQL and at most `limit` items emitted. Tag quota and pagination isolation suites `CrossTenant` and add their named files to `CrossTenantTestGateTests` when introduced.
- [x] **6.3.4** Compare the same workloads and plans from 6.1. Add a tenant and ordering index or a selective variant only if measurements justify it. Isolate any index migration, estimate write and lock costs, test upgrade and rollback, and leave the older API compatible. Record the measured tradeoff.

### 6.4 · Move the dashboard safely

- [x] **6.4.1** Regenerate SDK and API errors from the running API. Compare the live contract to the approved 6.2 shape. Review and stage the snapshot and both generated trees together before `pnpm check:generated`. Test exports, operation IDs and schemas. Add the two new operations to `FeatureStructureTests`, owner, test and navigator coverage. Expect 158 published operations if both ship and the baseline is unchanged.
- [x] **6.4.2** Update `apps/wallow-web/src/features/inquiries/api.ts`, exports, the [dashboard loader](../../../apps/wallow-web/src/app/routes/dashboard/inquiries/index.tsx) and [InquiryList](../../../apps/wallow-web/src/features/inquiries/components/InquiryList.tsx). Reuse the initial server-rendered page and provide an accessible load-more interaction with loading, retry, empty and end states. Keep detail reads unchanged.
- [x] **6.4.3** Use one SSR and client query-options factory. Preserve the first generated key segment with `_id` and tags for `queriesForOperation` and `queriesWithTag`. Scope cached pages by audience, tenant, user and filter without credentials. Check two SSR users and a delayed response arriving after switching tenants. Verify creation, status mutations and realtime changes refresh all loaded filtered pages and existing keys.
- [x] **6.4.4** Test SSR and hydration, browser navigation, load more, create, change status, reconnect, denied and cross-tenant cases. Recheck both legacy arrays with an older client. Document client migration. Retiring or silently truncating legacy arrays requires separate work. Serve the new routes on every API replica before switching the Web client or provide a tested fallback during a mixed rollout. Confirm rollback with an old client and preserve legacy arrays.

**Exit** · Existing contracts are intact. New queries are bounded, translated, authorized and measured. No duplicate or missing rows on an unchanged data set. The dashboard uses bounded reads and its cache follows the active tenant.

**Rollback** · Revert the Web reader first to the still-supported old queries. Retain additive routes while a client may depend on them. Remove an optional index separately only after checking live traffic and query plans.

## Phase 7 · Make consistency the default

**Outcome** · The next developer or agent can choose a pattern, find the tests and verify a change without reading this plan.

### 7.1 · Finish the ownership audit

- [x] **7.1.1** Rebuild the inventory from the final tree. Reconcile every original action, the additive summary features, public contracts, six message-only folders, protocol adapters and scheduled work. Record the production owner, decision, effect, test and evidence for each change or keep decision.
- [x] **7.1.2** Resolve every confirmed bypass, unused request and duplicate registration. Promote only deterministic checks to blocking CI after their positive and negative fixtures pass across all modules. Keep a narrow, tested exemption for legitimate reuse. Report uncertain dynamic cases separately and review them manually.
- [x] **7.1.3** Extend the existing CI discovery of `scripts/ci/test_*.py` and `test_wallow_navigate.py`. Run that discovery command locally and check the job wiring. Confirm actual runner execution at the Remote gate. Keep architecture tests, handler compilation, tenant and security gates intact. Verify a sample violation fails with the exact operation, offending path and corrective action. Do not add a redundant job.

### 7.2 · Teach the workflow with executable examples

- [x] **7.2.1** Update `api/AGENTS.md`, the navigation skill, module READMEs and the [messaging guide](../../../docs/architecture/messaging.md). Put the short decision rule and verification commands at the entry point. Link to maintained examples instead of duplicating a large architecture document.
- [x] **7.2.2** Document test ownership, direct versus dispatched paths, event versus command, how to add a receiver and how to preserve persisted identities. Include a bounded query, a policy-bearing write and an operation that safely calls a service directly.
- [x] **7.2.3** Run a clean-checkout exercise using only the entry guide and navigator. Trace `ScopesList`, `ApiKeysCreateApiKey`, an inquiry status update, a signed download and an email consumer. Locate action, owner, policy where present, effects and tests. Correct any misleading output. Keep no throwaway feature in the final diff.

### 7.3 · Verify the integrated revision

- [x] **7.3.1** Run the full local verification matrix on a clean candidate with disposable infrastructure. Retain environment versions, commands, exit codes, actual discovered tests, counts, skips and sanitized evidence. Resolve failures and rerun affected groups. List CI-only deployment and security jobs as pending until authorized publication.
- [x] **7.3.2** Compare the final OpenAPI, SDK, event and schema snapshots with phase 1. Permit only documented additions. Verify existing session cookies, bearer tokens, scoped keys, background jobs and durable messages still work across the upgrade. Test enabled and disabled module configurations.
- [x] **7.3.3** Rehearse previous → candidate → previous with two distinct build SHAs and disposable data. Follow the [prior procedure](../2026-12-30/2115-architecture-transition.md#repeating-the-compatibility-check) using this run’s compatible starting version. Check sessions, keys, client fallback, scheduled and queued work, object references and schema compatibility at each hop. Drain old issuers or keep issuance paused until quota safety is proven. Aliasing one image twice is insufficient.
- [x] **7.3.4** Record local readiness, compatibility evidence, unresolved risks, rollback owner and the candidate revision. Prepare one review summary. Mark local work ready for review when all local gates pass. Leave protected CI pending until a push is authorized. A passing local run grants no authority to publish, merge, release or deploy.

**Exit** · Every original and added operation has one accountable path. Checks reject the known violations. No unapproved compatibility changes remain. A clean checkout and a previous client can use the final build. Report local and remote gates separately as defined below.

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

Run from the repository root using the [developer guide](../../../docs/getting-started/developer-guide.md) and [test guide](../../../docs/development/testing.md). Set `BASE_SHA` to the verified base revision in the 1.1 handoff. Use Bash with `set -o pipefail` when collecting logs. The runner removes temporary TRX files. Preserve sanitized summaries, named scenario results and exit codes separately. Restore first. Record actual results against the tested commit. Prior PR results are baseline evidence only.

### Baseline and every code batch

```sh
dotnet restore api/Wallow.slnx
pnpm install --frozen-lockfile
python3 scripts/wallow-navigate.py check
python3 -B -m unittest discover -s scripts/ci -p 'test_wallow_navigate.py'
Configuration=Release ./scripts/run-tests.sh arch
git diff --check
git diff --cached --check
git diff --check "$BASE_SHA"...HEAD
```

### Select by changed area

Use the checks that match each step. In 1 run architecture, navigation and docs. In 2 and 5 add Identity, API integration, cross-tenant and authentication journeys. In 3 and 4 add the affected module suites, API integration and cross-tenant runs. In 6 include Inquiries, API integration, cross-tenant, generation and Web tests. In 7 run the full matrix on the integrated revision.

| Area | Required evidence |
| --- | --- |
| Module behavior | Use `./scripts/run-tests.sh identity all`, `./scripts/run-tests.sh branding all`, `./scripts/run-tests.sh storage all`, `./scripts/run-tests.sh notifications all` or `./scripts/run-tests.sh inquiries all` for the relevant module. Bare shorthands omit integration tests. Verify discovery of `LogoWriteTests`, `CompletePresignedUploadPersistenceTests` and `InquiryPersistenceTests` in their phases. |
| Persistence, handlers and composition | Run `./scripts/run-tests.sh api integration` against disposable Docker. Include `HandlerCodegenTests`, `MultipleHandlerSeparationTests`, `EventCatalogIntegrationTests` and the changed journeys. |
| Identity authority and persistence | Run `./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`. The Identity shorthand only selects the fast project. |
| Tenant boundaries | Run `dotnet test api/Wallow.slnx -c Release --no-restore --filter "Category=CrossTenant"`. Confirm each new isolation suite by name in results. Include its file in `CrossTenantTestGateTests` in the same batch. These cases overlap other suites. |
| SDK and Web | Follow [package instructions](../../../packages/AGENTS.md) to regenerate the SDK and API errors together. Review and stage `packages/sdk/openapi`, `packages/sdk/src/generated` and `packages/api-errors/src/generated` together. Then run `pnpm check:generated` and `pnpm check`. The drift script compares against the index. |
| Guides and agent tooling | Run `python3 scripts/ci/docs_check.py`. For published guide changes also build and check the rendered documentation as described in [docs instructions](../../AGENTS.md). |
| Before delivery | Use the [documentation review procedure](../../../CONTRIBUTING.md#documentation-review-before-pushing) for the exact outgoing range. Record reviewed paths, example checks, and unresolved limits. |

### Integrated acceptance

Run the baseline commands again before these checks. Use local disposable dependencies and the repository’s browser prerequisites. The configuration smoke needs Docker. The actual deployment and image scanning jobs require disposable CI and remain separate.

```sh
dotnet build api/Wallow.slnx --configuration Release --no-restore
dotnet format api/Wallow.slnx --verify-no-changes --no-restore
Configuration=Release ./scripts/run-tests.sh all
dotnet test api/Wallow.slnx -c Release --no-restore --filter "Category=CrossTenant"
pnpm check
./scripts/e2e.sh
bash scripts/ci/deployment-smoke.sh --config-only
python3 scripts/ci/docs_check.py
python3 scripts/wallow-navigate.py check
```

Use the [browser prerequisites](../../../docs/development/testing-e2e.md). Include a supported external relying party and an upgrade and rollback rehearsal. The combined .NET run does not replace browser tests. Record any opt-in external telemetry fixture that remains unavailable. Verify the required GitHub check on the exact integration head when delivery is authorized.

### Acceptance states

- **Blocked** · A required local check failed or could not run, a critical exception remains or evidence is missing. Name the step, impacted dependencies, last good SHA, owner and next action. A missed integration suite cannot count as green.
- **Ready for review** · All 23 step reviews, 75 verified local tasks, inventory decisions and seven local exits have evidence. The clean candidate passed the full local matrix and the real version-switch rehearsal. Keep the plan active while remote checks are pending.
- **CI verified** · Only after separate authorization, confirm the protected `CI / required` check and all applicable jobs on the actual PR head, including deployment smoke and security. Recheck any changed tip. Mark the plan completed only with the final evidence. If an evidence-only commit changes the head, recheck CI and record the final result in the handoff. Merge and deployment require separate instructions.

## Evidence log

The coordinator reviewed the integrated changes from the platform, feature and verification leads. Include reviewer, integrated SHA and a durable path to the detailed proof. Log each phase exit and its rollback point. Carry unresolved blockers forward on every handoff. Use synthetic identifiers and redact all sensitive values. A keep decision requires a link to the retained behavior and its proof. A failed or skipped required check leaves the step open.

| Step | Revision and changed paths | Behavior or keep decision | Verification and evidence | Rollback and open risks |
| --- | --- | --- | --- | --- |
| Baseline | `dbf6fb03` | Original five runtimes | [Prior green PR run](https://github.com/bc-solutions-coder/wallow/actions/runs/52975006023) · reproduce in 1.1 | Preserve this compatibility baseline |
| 1.1 | dbf6fb03 and 02ab2114 | Five runtimes. Integrated #473 and #474, including the architecture overview and API description. | Verification · 324 architecture checks, 156 published operations, two hidden streams and 77 other entries. | Preserve the original schemas and application versions. |
| 1.2 | 375e7eee, 43813241 | Select an owner by following calls from the action. | Platform · module guide and navigator tests, including direct reads, dispatch and local workflows. | Revert guide and navigator together. |
| 1.3 | 2ca74404, a0b7493b | Guard shared project edges, domain decisions and duplicate repository calls. | Verification · 338 initial checks. The new guard fails on the old Scopes pair and passes after its removal. | Restore advisory mode only for unresolved calls. |
| 2.1 | 7cf0fdbd · ApiKeyIssuanceTests | The old HTTP path returned two 201s with one slot, including across tenants. The direct service also admitted an extra key. | Feature · same-tenant and two-tenant barrier tests, distinct owner control. | Pause old issuers while deploying. |
| 2.2 | 7cf0fdbd, ed8bf3fe | Scope checks in CreateApiKeyWorkflow, owner-wide quota and insert under one PostgreSQL transaction. | Feature · 164 focused unit tests, 8 service and 12 HTTP cases. One 201 and one 422, cancellation, retry and lost acknowledgement. | Keep quota enforcement on rollback. Never return a credential twice. |
| 2.3 | 6f38b68f | Keep one direct IApiScopeRepository read. No caller or stored use of the duplicate query was found in the source or disposable database. | Verification · 8 integration and 7 controller cases, zero reads on denial, one on success. | Check live delayed work before rollout. Restore both message types together if needed. |
| 3.1 | f1f6c002 | Preserve upload, conflict, cancel and cleanup behavior. | Platform · 114 original cases plus concurrent writer characterization in LogoWriteTests. | Uncertain outcomes retain both objects. |
| 3.2 | 45bd32b5 | Separate logo upload and delete coordination from the committed-reference decision. | Platform · 129 Branding tests, including storage-off text edits and refused logo changes. | Restore workflow and service together. |
| 3.3 | d30b3ab7, 6dcbf8a4, 70c32c7f | Deliver audit and display name changes through separate durable queues. | Verification · BrandingDeliveryTests captured zero recoverable messages before and two after interrupted flush. Recovery passed. | Drain each queue and verify the committed reference before cleanup. |
| 4.1 | 43db190a, c2bcd3bd · Storage | 20 actions. Direct writes and signed reservations now share quota admission. | Platform · 556 tests, including deferred cleanup and cancellation. Two 640 KiB writes under a 1 MiB limit previously both succeeded. One can now commit. | Drain old writers and retain both guards. Expiry alone never frees a pending reservation. |
| 4.2 | 001eead8 · Notifications | 19 actions and six message-only features. WebPushCredentials owns retirement and registration eligibility. | Verification · WebPushCredentialsTests and the additional ledger distinguish DeliverPush from the five compatibility handlers. | Keep the old key until existing registrations are accounted for. |
| 4.3 | 8934ec8e, d30b3ab7, 00423459 | 47 public events, 51 receiver locations, eight independent Inquiries reactions. Restore settings discovery and remove disabled schedules. | Platform · all-on, each optional module off and all optional modules off. Eight focused flag, job and settings checks passed. | Drain queues, check delivery receipts and expect possible duplicate mail after provider acknowledgement loss. |
| 5.1 | 3da294e6, 001eead8 | 20 actions. RoleCatalog materializes role names. Assignment policy operates on values. No controller EF exception remains. | Verification · 212 focused unit cases, RoleCatalogTests, tenant settings and setup locators in the ledger. | Revert the projection and scoped registration together. |
| 5.2 | 944dffa4 | 51 actions. Share telemetry revocation and keep client naming decisions separate from registration effects. | Feature · 26 organization, 5 invitation, 6 client and 14 organization-client dispositions, including registration tests. | Retain both public aliases. |
| 5.3 | 3cb9d955, c2bcd3bd | 34 actions. A verified external account link must still satisfy local MFA. | Verification · 117 callback and registration cases plus 37 MFA cases. Enrollment, challenge, exemption and grace period covered. | Preserve the MFA correction independently. |
| 5.4 | 8198e3fe | Separate seven protocol and development adapters from 109 Identity actions. | Verification · IdentityAdapterTests, EndSessionRevocationTests, MembershipStatusGateTests and DevelopmentRouteTests. | Keep old callback, session and client identities readable. |
| 6.1 | dbf6fb03 · Inquiries | Seven existing actions retained, including legacy unbounded arrays. | Platform · baseline measured on PostgreSQL, legacy full-array comparisons below. | Preserve writes, handlers and durable event IDs. |
| 6.2 | 001eead8 · HTTP contracts | Two additive paths, first page 25, maximum 100. Cursor purpose binds audience, tenant, caller and normalized filter for 15 minutes. | Coordinator · new OpenAPI schemas, authorization matrix and response example in the module README. | Deploy API before Web. |
| 6.3 | 001eead8 · queries | Seek on creation time and typed ID. Reauthorize, filter, project five fields and take one extra row. | Verification · 177 non-integration Inquiries tests and 15 focused HTTP cases covering ties, cross-replica reads, rotation, expiry, altered cursors and changes between pages. | Existing indexes retained. Monitor selective reads and ties. |
| 6.4 | 001eead8, de36f09c, c2bcd3bd · SDK and Web | Hydrate the scoped first page. Reject stale tab expectations, hide denied data, restart rejected cursors and refresh loaded pages by tag. | Verification · generated drift check, 100 Web cases and 108 SDK proxy tests passed. | Restore the old Web reader first. Keep additive endpoints until clients stop using them. |
| 7.1 | a0b7493b · ownership | Reconcile the original actions plus two additions. Block only a proven bypass. | Verification · 347 architecture tests, 186 CI Python tests and the ledgers below. | Keep uncertain helper or dynamic resolutions advisory. |
| 7.2 | 00423459, 001eead8 · guides | Teach decisions, effects, tests, receivers and rollout from the operation folder. | Platform · clean checkout traced ScopesList, ApiKeysCreateApiKey, InquiriesUpdateStatus, StorageGetPresignedDownloadUrl and InquirySubmittedEvent. All 14 navigator tests passed. | Keep examples aligned with the owner. |
| 7.3 | 61b52313, de36f09c, c2bcd3bd · version switch and verification | Single integration branch. No provider or tenant schema change. | Coordinator · see verification record and PR checks. | Merge after green CI and review. Deployment is separate. Revert Web first, preserve quota, MFA and durable processing. |

### Verification record

The baseline was `dbf6fb03`. Upstream `02ab2114` changed checkout tooling and its guides.
The next base, `34593a97`, clarified the architecture and API description. The integration
keeps that description, the new overview and the operation examples together.
The coordinator integrated work in one branch. The three reviewers covered architecture and Identity,
API keys and scopes, and platform behavior and delivery. The dashboard received a separate review
for session switches, expired continuations and permission loss.

| Inventory at the implementation revision | How to read it |
| --- | --- |
| [160 actions](vertical-slices/actions.csv) | Start with the stable key or operation ID. Follow the calls, decision, effect, test and disposition. 158 published, two hidden. |
| [77 other entries](vertical-slices/additional.csv) | Includes protocol adapters, message-only features, real-time endpoints, shared services and jobs. Entries can overlap the focused ledgers. |
| [47 public facts](vertical-slices/events.csv) | 34 with producers and consumers, nine with no receiver, four declaration-only. Inbox and outbox registration still need runtime tests. |
| [Six recurring jobs](vertical-slices/jobs.csv) and [module switches](vertical-slices/flags.csv) | Four unconditional jobs plus two optional jobs. The table describes expected registrations at startup. |

Source references are pinned to this implementation. An indirect call in the last column is a
navigation hint. For those 45 rows, check the resource review, settings implementation or protocol
helper before changing the behavior. A matching name alone does not prove dispatch. The 69 contract
files and all 36 migration files match the baseline. The live OpenAPI comparison preserved every
existing operation and schema. Two new paths add `InquirySummary` and `InquirySummaryPage`. Both use the existing
`HttpValidationProblemDetails` schema for validation errors. Both generated trees were rebuilt together. The error codes are unchanged.

#### Inquiry measurements

Release API, disposable PostgreSQL 18.7, seeded 2,048-byte messages, repeated creation times,
5% Closed and 75% owned by the test submitter. Each case ran five warm-ups and 30 measured reads
through the same API host and credentials. The timer includes the response body. Each request made
one inquiry SELECT. The two columns for time show p50 and p95 in milliseconds. These local timings
are sensitive to build load and do not define production latency targets.

| Tenant rows | Selection | Legacy rows / bytes | Page rows / bytes | Legacy time | Page time |
| ---: | --- | ---: | ---: | ---: | ---: |
| 25 | All | 25 / 59,718 | 25 / 3,307 | 82 / 356 | 102 / 263 |
| 25 | Closed | 1 / 2,369 | 1 / 163 | 73 / 1,269 | 54 / 354 |
| 25 | Submitted | 19 / 45,525 | 19 / 2,518 | 89 / 422 | 71 / 489 |
| 10,000 | All | 10,000 / 23,884,001 | 25 / 3,570 | 1,136 / 1,677 | 70 / 231 |
| 10,000 | Closed | 500 / 1,184,001 | 25 / 3,639 | 148 / 312 | 74 / 200 |
| 10,000 | Submitted | 7,500 / 17,970,001 | 25 / 3,564 | 884 / 2,293 | 66 / 253 |

The large tenant’s first page used the creation-time index and an incremental sort on ID.
PostgreSQL measured 1.51 ms for the unfiltered page, 0.45 ms for Closed and 0.25 ms for the
submitter. No index or migration was warranted here. Recheck skewed tenants and deep pages
before extrapolating. The API reads at most 26 projected rows for a page of 25. A seek has this form.

```sql
SELECT id, name, company, status, created_at
FROM inquiries.inquiries
WHERE tenant_id = @tenant AND (created_at, id) < (@after_time, @after_id)
ORDER BY created_at DESC, id DESC
LIMIT @limit_plus_one
```

The first page omits the seek. The submitted and filtered variants also constrain submitter
and status in SQL. The small-tenant median for all items and the submitted p95 initially increased. A second run
reversed both differences, with all-items p50 of 113 vs 81 ms and submitted p95 of 576 vs 278 ms.
Closed p50 went from 104 to 271 ms in the repeat. With concurrent build load, the small-case timings
do not establish a consistent advantage. Accept the bounded response and smaller payload, and
check latency on a dedicated runner before drawing performance conclusions.

#### Version switch

The original `dbf6fb03` binaries created a disposable PostgreSQL database, a session and
cookie, a scoped API key, a stored inquiry, a Branding reference and a local Storage object.
The producer exited after commit with three incoming envelopes and three scheduled jobs.
The candidate at `61b52313` used the same database, object storage and Valkey key ring.
After migrations and seeding, it retrieved the original row under the old key, listed the
same active session, opened the original object and executed all three delayed job types.
It drained all three queues. Replaying the event ID left one in-app notification.

The old binaries then reopened the same data, resolved the key and session, read the logo,
saw the three succeeded jobs and replayed the event without duplicating the in-app effect.
The schema-only PostgreSQL dump matched at all three points. No pending or dead-lettered
envelopes remained. SMTP was unreachable in this isolated fixture. This demonstrates independent
in-app recovery and does not establish external email delivery. No concurrent issuance ran
during the version switch.

#### Integrated verification

The release candidate was [`c2bcd3bd`](https://github.com/bc-solutions-coder/wallow/commit/c2bcd3bd5558b66969bddef42b534919025c2b21). The [required check](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164131976100)
passed on the [implementation run](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137). For the evidence-only update, follow the [PR checks](https://github.com/bc-solutions-coder/wallow/pull/476/checks)
for the current merge revision. Counts overlap across suites.

| Area | Outcome |
| --- | --- |
| Backend | [5,050 unit tests](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164124220991), [494 integration tests](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164124221156) and [217 cross-tenant cases](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164124220916) passed. These include the separate Identity integration project, handler compilation, independent event delivery and the catalog. |
| Tooling | [Release build and formatting](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211244), [SDK and Web](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211317), [live contract](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211333) and [docs](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211177) passed. Local checks covered the five navigation examples, all 46 rendered guides, two docs stack tests and four DocFX tests. |
| End to end | [Browser and deployment](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164127102411) passed. Chromium ran 40 Auth, 11 Web and 13 cross-app cases. The optional inquiry trace requires registered Grafana access and local mail delivery. This case was skipped. |
| Security | [Container scan](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164127102564) and CodeQL for [C#](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211439) and [Actions](https://github.com/bc-solutions-coder/wallow/actions/runs/53004788137/job/164120211342) passed. |

The initial integration run found a duplicate organization slug in the telemetry fixture,
a role read count that included setup and a duplicate validation schema. The final tests use
independent organization names, count the unfiltered role-name projection and verify the standard
400 contract on both routes. All three failures passed on rerun.

In a separate Chromium run, 26 inquiries shared one timestamp. The hydrated page showed
25 rows and loading more produced 26 unique names. A full document reload used to lose the second page.
The router link now returns from a status change with the reviewed row visible. Submitting a
new inquiry refreshed both pages. The test isolated the external app’s readable localhost CSRF
cookie as in the repository’s cross-app logout test. Web’s session and CSRF checks stayed enabled.

The external client covered consent rejection, the S256 code flow, refresh rotation, both
UserInfo verbs and logout. The service account could read inquiries and received 403 outside
its catalog scope. These tests used disposable data and Mailpit.

#### Final review

Three reviewers checked ownership, runtime behavior and delivery. The coordinator verified
the fixes on `c2bcd3bd` against the affected tests and the integrated checks above.

- **Identity and Auth** use the linked local account even when a provider changes or omits
  its email claim. An enrolled user who needs verification goes to the challenge. A user
  past the organization's enrollment grace period goes to enrollment. Both screens wait
  for server approval of absolute destinations before continuing. Confirmation upgrades
  the partial cookie only after a valid code. Tests use simulated external providers.
- **Storage** preserves the quota error when the provider cannot delete an uncommitted
  object. The log records only the failure type. Cancellation still propagates.
- **Inquiries** removes denied rows and reloads the session before a retry. This protects
  a reader whose organization or account has changed in another tab.

#### Local checks

The Release build and formatter, 217 cross-tenant tests, `pnpm check`, nine deployment
configurations, 46 rendered guides and all 158 published navigation entries passed.
The 959 Auth and 548 Web tests include the new redirect and retry coverage.

The first combined backend run discovered 14 projects, including 295 Identity integration
tests. It caught an outdated 400 response schema and a test inspecting cleared logger
state. The corrected groups passed with 46 API cases and 556 Storage cases. The logger
now records the formatted message as it is written. A separate run covered 117 external
login and registration cases and 37 MFA cases. Use the integrated run above for the
complete candidate counts.

After a local Docker space failure, the coordinator removed temporary build layers and
reran `./scripts/e2e.sh` with the seven prebuilt test images. All 64 browser cases passed
with the same optional telemetry skip as CI. The stack was disposable.

#### Delivery

[PR #476](https://github.com/bc-solutions-coder/wallow/pull/476) is the only integration PR. The release coordinator owns rollback.
Production rollout is a separate decision.
Drain all old quota writers before allowing new writes. Roll the API out to all replicas before
switching Web. On rollback, restore the old Web client first. Keep previous Data Protection keys,
the fixed quota checks, MFA decision and durable consumers until work has drained.

### Acceptance record

| Gate | Responsible role | Evidence needed | State |
| --- | --- | --- | --- |
| P1 | Coordinator | Count reconciliation, guard fixtures and flag matrix | Accepted |
| P2 | Verification | HTTP and direct quota proof and single catalog path | Accepted |
| P3 | Verification | Durable delivery, concurrency and recovery proof | Accepted |
| P4 | Coordinator | Storage and Notifications dispositions and runtime graph | Accepted |
| P5 | Coordinator | 109 actions, seven adapters and zero expired exceptions | Accepted |
| P6 | Verification | SQL, benchmark, SDK compatibility and tenant-safe UI | Accepted |
| P7 | Coordinator | Integrated matrix, real rollback rehearsal and local review summary | Accepted |
| Remote | Coordinator | Authorized PR head, required CI, deployment and security links | Verified on `c2bcd3bd` |

## Deferred work

Finbuckle and tenant schema changes remain independent. Leave any provider evaluation for a separate proposal. Retiring the original list APIs, general HTTP replay caching and adopting a new dispatch framework are outside this implementation. If clients need safe retries for independent submissions, design a dedicated replay contract with caller scope, expiry and payload matching. The current outbox covers an existing transaction and cannot deduplicate a new HTTP command.
