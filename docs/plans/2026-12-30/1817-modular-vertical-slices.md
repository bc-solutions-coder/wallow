**status: active**

# Wallow modular monolith implementation plan

**Start with Inquiries.** Keep one application. The target has five modules — Identity (including API keys), Branding, Notifications, Storage and Inquiries. Give a contributor one folder per operation, one place to find the business rule and a test that protects each boundary. The first milestone is a working Inquiries module with its seven existing routes in seven feature folders. Measure that change before rewriting data access or delivery.

**Review scope.** The branch incorporates [#440](https://github.com/bc-solutions-coder/wallow/pull/440) at [35185eb4](https://github.com/bc-solutions-coder/wallow/commit/35185eb4f6aa37603fad0ac5ef2c7e8a69332f36). Identity owns API keys. Steps 8.1–8.3 and the key-specific checks in 1.2.4 stay with the Identity owner. The runtime and tests for Identity are unchanged against that revision. Keep both layout checks until Identity's owner decides how to organize it.

## Implementation record

The numbered reviews below were the original proposal. The implementation uses a single local branch with separate commits for the Inquiries milestones. The three subsequent runtime moves share one commit. Checked tasks record local evidence or an equivalent implementation. Open tasks include checks that need an independent reviewer, deployment evidence or more extensive testing. This plan stays active through release review.

| Scope | Implemented and tested locally | Where to start reviewing |
|---|---|---|
| 1–2 | HTTP characterization, status matrix, source and compiled dependency checks, tenant filters and registry coverage for both layouts | [HTTP tests](../../../api/tests/Wallow.Api.Tests/Integration/Inquiries/InquiryHttpTests.cs), [architecture tests](../../../api/tests/Wallow.Architecture.Tests/Modules/) |
| 3 | Inquiries runtime, existing EF history, seven action folders and matching tests | [GetInquiries](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Features/GetInquiries/), [UpdateInquiryStatus](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus/) |
| 4 | Four scoped projections, three transactional writes, replay-safe in-app effects and eight durable local subscriptions | [Persistence tests](../../../api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/Infrastructure/Persistence/InquiryPersistenceTests.cs), [recovery test](../../../api/tests/Wallow.Api.Tests/Integration/Inquiries/InquiryDeliveryTests.cs) |
| 5 | Three public v1 events keep their names and payloads. The host includes their contract assembly in AsyncAPI. Navigation follows typed mappers and reports unverified publication. | [Contracts](../../../api/src/Modules/Inquiries/Wallow.Inquiries.Contracts/Events/), [module creation](../../architecture/module-creation.md) |
| 6–7 | Three Branding, twenty Storage and nineteen Notifications actions. Providers and delivery policies remain inside their owners. Old Hangfire job names remain readable and writable. | [Branding](../../../api/src/Modules/Branding/README.md), [Storage](../../../api/src/Modules/Storage/README.md), [Notifications](../../../api/src/Modules/Notifications/README.md), [job compatibility](../../../api/tests/Wallow.Api.Tests/Extensions/HangfireJobCompatibilityTests.cs) |
| 8.4 | Compared the Release OpenAPI document with the SDK snapshot, exercised upgrade and rollback to #440 and refreshed the contributor guidance. | [API instructions](../../../api/AGENTS.md), [messaging](../../architecture/messaging.md), [release checks](#verification-commands-and-evidence) |

### Local verification

The latest run of each of the 14 backend test assemblies totalled 5,290 passes and no skips. This includes reruns of the API and architecture assemblies. The API delivery test now checks the tenant header on all eight deliveries for the inquiry it created. A shared test host can finish other requests' queued deliveries during the same tracking session.

A separate registration check used the host's module selection and MVC removal methods, inspected the enabled handler assemblies and context registrations, and resolved the aggregated error catalog. It also checked the submit and device-registration validators. Each was present once when its module was enabled and absent otherwise. The worker discovers migration contexts independently of the API flags.

| Inquiries | Notifications | Inquiry actions / errors | Notification actions / errors | Expected delivery |
|---|---|---:|---:|---|
| Off | Off | 0 / 0 | 0 / 0 | No inquiry endpoint or receiver |
| Off | On | 0 / 0 | 19 / 10 | Receivers remain available for earlier work |
| On | Off | 7 / 2 | 0 / 0 | Submission commits without scheduling delivery |
| On | On | 7 / 2 | 19 / 10 | Submission, status and public comment have 3, 2 and 3 destinations |

The matrix checks composition. The HTTP and recovery tests exercise the behaviors separately. Drain or preserve accepted envelopes before disabling the receiving module. A flag change does not establish that an existing queue is empty.

### Decisions for review

- Keep one runtime per migrated module. For the list query, status update and comment write the action, local request or message, and coordinating handler now fit in one feature folder. The old list read also needed the repository. Domain rules and receiving modules still have separate owners. This is a source comparison. Independent developer timings remain open.
- A disposable three-file template fit GetInquiries. It produced an unused message and handler for each Branding operation sampled. Repeating the trial preserved local edits. Keep the two worked examples and the structural tests. Skip a universal generator.
- The writes now publish committed inquiry events. Enabling Notifications therefore has a real delivery effect. Staff recipient selection uses the registered `InquiriesRead` permission. A comment lookup in another tenant returns 404. Review the recipient change and the delivery implications before deployment.
- The worker preserved the four migration histories and a seeded inquiry through upgrade, a second run and rollback to #440. The Release document matched the checked-in SDK for all 124 paths and 156 operations after excluding the server address. Storage and v1 payload checks used disposable local and S3-compatible storage and synthetic messages. They do not validate production credentials, live backlogs or every dead-letter payload.
- The committed recovery test suppresses the final in-memory flush and re-enqueues the persisted envelopes. A separate process rehearsal used the Development host with disposable PostgreSQL and Valkey. The producer exited after commit with one inquiry and three incoming envelopes. A second process connected to the same database, detected the stale worker and handled all three automatically. The row count remained one. This verifies restart recovery for a submission. It does not prove exactly-once delivery to an external provider.
- A separate Storage rehearsal completed one clean and one rejected upload with a controlled scanner, then exited. The next process returned both saved decisions without calls to the scanner or storage provider. Both files still counted toward quota. The [PostgreSQL regression tests](../../../api/tests/Modules/Storage/Wallow.Storage.Tests/Features/CompletePresignedUpload/CompletePresignedUploadPersistenceTests.cs) exercise the same decisions across fresh contexts.
- Keep the two legacy Hangfire names through the rollback window. Drain pending deliveries before reverting to a build without the new local subscriptions. Reissue local presigned links on restart. In-app inserts deduplicate retries. External email and SSE may repeat. Submissions with Notifications off do not schedule a later backfill.

## Delivery map

| Phase | Deliverable | Proposed reviews | Advance when |
|---|---|---|---|
| 1 | Reproducible behavior and safety baseline | 01 | The current API, domain, delivery and database behavior can be compared. |
| 2 | Architecture checks that cover both layouts | 02 | Negative tests fail for the right violations. |
| 3 | Single runtime and seven Inquiries slices | 03, 04 | Existing callers, data and flags work unchanged. Evaluate navigation here. |
| 4 | Direct queries and reliable commands | 05, 06a, 06b | Writes and messages survive rollback, restart and replay tests. |
| 5 | Extracted contracts and pilot decision | 07, 08 | Compatibility, safety and adoption evidence support expansion. |
| 6 | Branding | 09, 10 | Ownership, permissions, logo access and caching still hold. |
| 7 | Storage and Notifications | 11, 12 | Upload, quota, retry and delivery paths still hold. |
| 8 | Identity including API keys, then closeout | 13, 14 | Authentication, key revocation and tenant journeys pass across modules. |

The plan contains **8 phases, 30 steps and 111 tasks**. The first nine pull requests cover Inquiries. Numbers 09–14 are follow-on review groups. Split each group by the steps below, particularly Identity. These labels identify planned reviews. GitHub assigns its own numbers. The rollout order does not change module registration order.

**How to use this plan.** Start at 1.1. Each step lists prerequisite steps and verification suites. Work through its checkboxes in order. A step is done only when its acceptance check passes. Attach the test output, relevant diff and rollback point to the review. If a test exposes an existing defect, separate the fix from the file move and record the difference. Keep unrelated changes on their own branches.

## Design decisions

- Keep MVC, Wolverine, FluentValidation, PostgreSQL, OpenIddict, tenant filtering, the module registry and generated TypeScript SDK. No new service, queue provider, frontend rewrite or change to the public v1 contract.
- Use one runtime project per migrated module. Add a module-owned Contracts project when other modules consume its public types. Keep commands and queries private to the runtime unless an existing cross-module caller genuinely needs one. Public visibility for generated code does not authorize a runtime project reference.
- Handlers coordinate I/O. Domain methods decide valid transitions. An HTTP action may dispatch a message. A handler may not call another handler, directly or through a helper. Keep at most one visible DbContext per Wolverine chain. Retain a service when it owns reusable behavior or an external adapter.
- Preserve existing route names, schema names, EF history, message identities and opt-in behavior. Use a separate design decision for pagination, new events or changed permissions. Run migrations with Wallow.MigrationService.
- Apply [the repository contribution workflow](https://github.com/bc-solutions-coder/wallow/blob/312485b997168b81a898c0d26295363042a512a6/CONTRIBUTING.md) and the scoped instructions for each area. Record product decisions separately from delivery work.

### Identity owns API keys

Keep key issuance, listing, revocation and authentication together under Identity. Use separate feature folders for the operations, for example `Identity/Features/ApiKeys/{CreateApiKey,ListApiKeys,RevokeApiKey}` relative to the module layout. Keep request authentication in Identity’s authentication pipeline. Inquiries consumes the resulting principal, permissions and tenant. It has no reason to reference a key service, key table or Identity runtime. Follow the same rule for the other business modules.

**Identity owner checklist.** Use #440 as the baseline. Keep any further changes to key handling in the Identity workstream.

- **Discovery.** Reconcile the [registry](../../../api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs), [controller map](../../../api/src/Wallow.Api/WallowModules.cs), [middleware](../../../api/src/Wallow.Api/Program.cs), projects, flags, test filters and module guides. On the merged revision, expect Identity to own the key routes and middleware exactly once. Track the old flag’s intended behavior separately from core login.
- **Persistence.** The reference [worker](../../../api/src/Wallow.MigrationService/ModuleMigrations.cs) assigns `module.SchemaName` to every context’s history table. [ModuleSchemaTests](../../../api/tests/Wallow.Architecture.Tests/Modules/ModuleSchemaTests.cs) compares that declaration with committed migrations. If keys stay in `apikeys` under a separate context, verify an explicit per-context schema mapping in both hosts and the corresponding architecture checks. If the merge moves key data to Identity’s schema, verify the forward migration, history, existing keys and rollback using populated data. Keep either decision out of the Inquiries file move.
- **Compatibility.** Preserve the existing route and operation IDs unless a separate contract change is approved. Trace consumers of `IApiKeyService` before deciding its visibility. Keep internal implementation details in Identity. A real external caller can use a narrow contract or the authenticated principal.

### Where a status change belongs

Use this example to review the target structure. Keep the HTTP contract and the existing action name `UpdateStatus`. The domain owns the three legal transitions. Every other operation in the phase 3 matrix has a sibling folder.

```text
api/src/Modules/Inquiries/
  Wallow.Inquiries/
    InquiriesController.cs
    Features/UpdateInquiryStatus/
      InquiriesController.UpdateInquiryStatus.cs
      UpdateInquiryStatusRequest.cs
      UpdateInquiryStatusCommand.cs
      UpdateInquiryStatusValidator.cs
      UpdateInquiryStatusHandler.cs
      InquiryStatusChangedMapper.cs          (only for the explicit publisher)
    Domain/Entities/Inquiry.cs               (TransitionTo)
    Domain/Events/InquiryStatusChangedDomainEvent.cs
    Persistence/InquiriesDbContext.cs
    Messaging/InquiryEventWriter.cs          (only for the explicit publisher)
  Wallow.Inquiries.Contracts/
    Events/InquiryStatusChangedEvent.cs      (after compatibility checks)
api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/
  Features/UpdateInquiryStatus/
    UpdateInquiryStatusValidatorTests.cs
    UpdateInquiryStatusHandlerTests.cs
    UpdateInquiryStatusAllTransitionsTests.cs
    InquiryStatusChangedMappingTests.cs
api/tests/Wallow.Architecture.Tests/
  Modules/FeatureStructureTests.cs
  Modules/EventTopologyTests.cs
```

A change to an HTTP body starts in the feature. A new legal transition starts in `Inquiry.TransitionTo` and its transition tests. A new notification channel starts in Notifications. Change the integration contract only when the subscriber needs additional information.

### Handing off one step to a coding agent

Use the step ID as the unit of work. Give the agent the relevant files and tests, plus the following instructions. Treat a decision to defer a conditional task as a recorded outcome with a reason. Never count a skipped safety check as a pass.

> Work on step [step ID] of this plan at the current reviewed revision. Confirm the prerequisites, implementation approval and applicable repository instructions. Read the named feature, its tests and direct callers. Complete the unchecked tasks in order and keep unrelated code unchanged. Preserve public behavior, tenant isolation and message compatibility. If the design conflicts with the live code, show the conflict and its impact before changing scope. Run the listed checks. Report changed paths, test results, unresolved risks and the rollback point. Stop at this step’s acceptance criteria. Do not advance the rollout or publish changes.

## Phase 1 · Establish the baseline

### 1.1 · Prepare a reproducible checkout

**PR 01** · Start here · Checks include Setup, Navigation

- [x] **1.1.1** Record the base SHA and worktree state. Record the current API key owner and the Identity merge revision if landed. Reconcile edits in Inquiries tests, ModuleRegistryTests and the SDK. Save the last known-good application and migration-worker revisions for rollback.
- [x] **1.1.2** Restore the pinned toolchain. Use a fresh PostgreSQL database and isolated cache, a fake mail sink and two tenants. Build and record fast and integration suite totals, failures and skips.
- [x] **1.1.3** Inventory runtime projects, module-test files and shared Inquiries events. The reference snapshot has 63 module files, 37 module-test files and three shared event files. Investigate differences instead of forcing the old counts.
- [ ] **1.1.4** Capture two baselines with the same seeded data. Measure a small and a large list request, then record files opened and time to identify the owner for a filter, a transition and a comment notification. Record test commands and agent or developer setup. Agree on acceptable performance variance before timing the new build.

**Acceptance** · A second contributor can run the same checks from the recorded revision. Baseline failures are identified separately from migration failures.

### 1.2 · Freeze all seven HTTP behaviors

**PR 01** · After 1.1 · Checks include Feature, HTTP, Navigation

- [x] **1.2.1** Add parameterized HTTP tests under `api/tests/Wallow.Api.Tests/Integration/Inquiries/`. Cover authenticated readers, writers, submitters, other users, service accounts, anonymous callers and a second tenant.
- [ ] **1.2.2** Snapshot the operation IDs, route templates, JSON names, response codes, Location header, validation payloads and error codes. Match the HTTP matrix below against the emitted OpenAPI document and the generated client.
- [x] **1.2.3** Exercise all 16 old/new status pairs with a controlled clock. Assert three forward transitions succeed and every repeated, skipped or backward transition is rejected. Verify the actual status endpoint translates the business error.
- [ ] **1.2.4** Exercise Inquiries through the actual authentication pipeline with synthetic API keys. Compare allowed, insufficient-scope, invalid, revoked and cross-tenant requests on the active branch. Verify that a response never leaks SubmitterIpAddress. Check UTC conversion, null timestamp fallback, unknown status text, comment ordering and visibility.

**Acceptance** · Every operation has a positive case and an applicable denied or boundary case. Cross-tenant reads, writes and comments fail without exposing another tenant’s data.

### 1.3 · Trace the four event paths

**PR 01** · After 1.1 · Checks include Feature, Delivery

- [x] **1.3.1** Submit, change status and add a public comment through the HTTP API. Record the domain fact, publisher, envelope type, destination mode and observed effects. Compare with the direct-publish tests in MultipleHandlerSeparationTests.
- [x] **1.3.2** Trace EmailVerifiedEvent through EmailVerifiedInquiryLinkHandler. Seed identical email addresses in two tenants, including a previously linked inquiry. Replay the event and verify only eligible records in the intended tenant change.
- [ ] **1.3.3** Capture sanitized old envelopes for the three outgoing events, including event ID, time, type header and tenant metadata. Inspect retries, scheduled messages, dead letters and any durable local requests whose assembly might change.
- [x] **1.3.4** Reproduce the potential early tenant capture in InquiryComment.Create. Compare its fact with the actual row, context, envelope and SSE recipient. Check internal comments and both author directions.

**Acceptance** · Each path has a verified result or a specific failing reproduction. Resolve a confirmed isolation defect before continuing. If required publication is missing, pull the targeted repair from 4.4 into a standalone change before relying on delivery. Keep the failing case as a regression test.

### 1.4 · Capture persistence and module discovery

**PR 01** · After 1.1 · Checks include Database, Boundaries

- [x] **1.4.1** Apply the current migrations to a disposable empty database. Save a second populated test database with synthetic rows and expected counts, history IDs, indexes and schema names.
- [x] **1.4.2** Record behavior with Inquiries and Notifications independently enabled and disabled. Verify routes, handler assemblies, error catalog, validator registrations and what the migration worker sees.
- [ ] **1.4.3** Record query counts, rows, ordering and tracking for the four reads and three writes. Capture the existing result when two concurrent writers attempt the same status change.

**Acceptance** · Empty and populated baselines can be rebuilt, the four flag combinations have expected results, and the next phase has test evidence to compare.

**Exit and recovery.** Keep these characterization tests and sanitized fixtures. No deployment change is required. Do not commit real credentials, contact details, raw database copies or production message payloads.

## Phase 2 · Protect the boundaries before removing assemblies

### 2.1 · Make architecture discovery layout-aware

**PR 02** · After 1.2, 1.3, 1.4 · Checks include Boundaries

- [x] **2.1.1** Under `api/tests/Wallow.Architecture.Tests/Modules`, add a test-only ModuleLayout descriptor and ModuleLayoutCoverageTests. Compare all shipped module projects with WallowModuleRegistry.All. Distinguish runtimes, shared libraries and contract projects.
- [x] **2.1.2** Replace TestConstants’ Domain DLL glob with registry-backed descriptors. For legacy modules resolve Domain, Application, Infrastructure and Api. For a consolidated module resolve one runtime, its domain types, controller types and separate contracts.
- [x] **2.1.3** Exercise both layouts with fixtures. Fail on an unaccounted project, missing registered assembly, empty type selection or duplicate handler assembly. Use the reviewed module list for the target revision. The snapshot has six registrations. After the merge, expect five and assert API key route coverage under Identity.
- [x] **2.1.4** Update hardcoded paths and assembly lookups in MigrationRemovalTests, ModuleRegistrationTests, ModuleErrorCatalogTests, ModuleToggleTests and MultiTenancyArchitectureTests. Keep ModuleSchemaTests and ModuleRegistryTests as independent comparisons. Reconcile ProblemWriterGuardTests and key middleware paths when the merge lands. Fail on duplicate ownership.

**Acceptance** · Removing a fixture’s Domain assembly or registry entry fails explicitly. No existing module test silently drops out of discovery.

### 2.2 · Enforce dependency direction inside one project

**PR 02** · After 2.1 · Checks include Boundaries

- [x] **2.2.1** Add ModuleReferenceTests. Reject foreign runtime references in evaluated project references and compiled dependencies. Allow audited platform, composition and test references. Check contract identity by assembly, including records retaining their old namespace.
- [x] **2.2.2** Extend CleanArchitectureTests, ModuleIsolationTests and SharedContractsTests. Use NetArchTest and Mono.Cecil to prohibit EF, MVC, Wolverine and integration contracts from the domain. Reject controller persistence access and dependencies on another feature’s handler.
- [x] **2.2.3** Add Inquiries/DomainDependencyTests and TenantModelTests. Anchor checks on Inquiry and InquiryComment. Load the real EF model and verify filters, tenant properties and mapped indexes. Retain coverage for all other live modules. Prove that Inquiries cannot import an API key service or repository.
- [ ] **2.2.4** Prove the checks with isolated invalid fixtures. Inject one illegal domain dependency and one cross-module implementation reference. Assert each diagnostic names the offending type, forbidden dependency and intended alternative.

**Acceptance** · The same business boundary is enforced in both layouts. Positive and negative fixtures run in the fast suite.

### 2.3 · Protect dispatch, authorization and generated code

**PR 02** · After 2.1 · Checks include Boundaries, HTTP

- [x] **2.3.1** Adapt ApiConventionTests, ApiVersioningTests and DenyByDefaultAuthorizationTests to select actual controller types. Keep existing action, namespace, permission and version checks. Include partial controller files in source checks.
- [x] **2.3.2** Adapt CqrsConventionTests, WolverineConventionTests and WolverineCodegenPolicyTests. Match message types against the first parameter of public static and instance Handle or HandleAsync methods. Preserve handler visibility and existing code generation rules.
- [x] **2.3.3** Keep HandlerIsolationTests active for every registered assembly. Check one handler per request, any intentional fan-out for events and one registration per validator. Add a duplicate-handler fixture and a missing-authorization fixture.
- [x] **2.3.4** Add FeatureStructureTests, PublicContractTests and EventTopologyTests with baseline assertions. Switch naming and placement expectations in the same PR that moves each file. Separate event documentation discovery from runtime handler discovery.

**Acceptance** · A route without its policy and a duplicate request handler both fail. The real API host still compiles all enabled Wolverine chains.

**Exit and recovery.** Record the exact module set and test totals. Revert the descriptor changes independently if they reduce coverage. Do not merge the single-runtime cutover until both 2.2 and 2.3 pass.


## Phase 3 · Consolidate Inquiries and colocate the seven features

### 3.1 · Switch the project graph in one buildable change

**PR 03** · After 2.2, 2.3 · Checks include Setup, Boundaries, Database

- [x] **3.1.1** Create `api/src/Modules/Inquiries/Wallow.Inquiries/Wallow.Inquiries.csproj` as an SDK class library with Microsoft.AspNetCore.App. Merge the existing project and package references, preserve central versions and private EF Design assets. Keep namespaces unchanged in this step. Rehearse replay of any assembly-qualified messages identified in 1.3 before shipping the merged runtime.
- [x] **3.1.2** Move all four projects’ source into the runtime. Keep business logic, HTTP files, registration and repository call paths intact. Move the original migration, designer and snapshot together. Preserve the design-time context factory and generated namespaces.
- [x] **3.1.3** Replace the four entries in `api/Wallow.slnx`. Update Wallow.Api, Wallow.Modules.Registry, Wallow.Inquiries.Tests and affected test project references. Retire the four old projects only when the reference graph resolves.
- [x] **3.1.4** Update docfx.json metadata inputs in the same change. Its layered globs miss Wallow.Inquiries and the new contract project. Include consolidated projects and the contracts project as they land, preserve the infrastructure exclusions in docfx/filterConfig.yml and verify the public reference pages.
- [x] **3.1.5** Update the architecture inventory in the same commit. Compare the approved before and after module names. Only Inquiries changes layout in this PR. If Identity absorbs ApiKeys concurrently, review that delta first and refresh the baseline. Build from a clean checkout and demonstrate that stale DLLs are unnecessary.

**Acceptance** · The solution builds and no project references the four retired assemblies. The contract records still live in Wallow.Shared.Contracts. There is no new schema migration.

### 3.2 · Verify runtime composition and database compatibility

**PR 03** · After 3.1 · Checks include Boundaries, Feature, Database, HTTP, Docs

- [x] **3.2.1** Register the existing InquiriesModule once. Set HandlerAssemblies to the runtime assembly once, preserve the controller map in WallowModules and keep the same registry instances in both hosts. Update IWallowModule’s assembly documentation for both layouts.
- [x] **3.2.2** Preserve the Inquiries flag, IsCore=false, InquiriesDbContext, pooled tenant setup, no-tracking default, interceptors, validators, read registration, rate limiter and error catalog. Verify registration counts and generated service visibility.
- [x] **3.2.3** Run the worker against empty and upgraded disposable databases. Check the `inquiries` schema, `__EFMigrationsHistory` and `20260329204641_InitialCreate`. Re-run the worker and verify zero pending changes and unchanged seeded rows.
- [x] **3.2.4** Confirm disabled Inquiries removes routes and handlers, while the migration host still has the context. Compare generated OpenAPI, discovery and query behavior with phase 1. Rehearse starting the previous API and worker on the same database.

**Acceptance** · PR 03 includes both steps. Both hosts start independently. No SQL or API drift, duplicate discovery or lost registration is accepted.

### 3.3 · Split by operation without changing behavior

**PR 04** · After 3.2 · Checks include Feature, HTTP, Navigation

- [x] **3.3.1** Keep one partial InquiriesController class with route, authorization, constructor and shared helper methods. Under `Features/<Operation>`, place `InquiriesController.<Operation>.cs`, the message and handler. Keep action method names and the controller namespace unchanged.
- [x] **3.3.2** Move the four read paths in the matrix. Retain the existing GetComments ownership check through this PR. Move submit, status and comment bodies, validators and commands together. Keep the six HTTP wire types in their current API namespace.
- [x] **3.3.3** Place shared InquiryResponse under Http, local DTOs and mappings under Models, EF types under Persistence, the Identity subscriber under EventHandlers/Identity and the rate limiter under Services. Keep Domain and Migrations separate. Mirror operation names under the existing test project.
- [x] **3.3.4** Update namespace-dependent tests, navigation fixtures and module documentation. Preserve persisted message identities or prove replay before changing a message namespace. Compare the operation matrix and database traces with phase 1.

**Acceptance** · Seven controller action files, seven local messages, seven matching request handlers and three write validators are accounted for. The old API client works without regeneration changes.

### 3.4 · Decide whether the layout helps

**PR 04** · After 3.3 · Checks include Navigation, HTTP, Boundaries

- [ ] **3.4.1** Re-run the three baseline tasks in fresh sessions on the original and consolidated revisions. Alternate order and hold tool access and prompts constant. Record time to correct edit, files opened, relevant tests found and unrelated edits.
- [x] **3.4.2** Run the full authorization and dependency checks. Inspect a feature diff for accidental changes to persistence, domain behavior, event delivery or SDK output. Capture pre- and post-move results in the review.
- [x] **3.4.3** Choose whether to keep the merged runtime, restore a separate Domain project or retain just the feature folders. Record the decision before starting the read rewrite.

**Acceptance** · Continue with the consolidated default only if checks pass and at least two tasks improve on navigation without losing correctness. Otherwise retain the useful layout changes, adjust the descriptor and rebaseline.

**Exit and recovery.** This is the first independently usable milestone. Roll back the feature move before the project graph when both need reverting. Redeploy compatible application and worker builds together. No migration reversal is expected.

### HTTP matrix for steps 1.2, 3.3 and 4.1

All paths are relative to `/v1/inquiries`. Keep the original GUID route constraints. Each feature owns its named Command or Query, handler and matching tests.

| Folder | HTTP and operation ID | Acceptance case |
|---|---|---|
| GetInquiries | GET root · InquiriesGetAll | InquiriesRead, newest first, complete array, optional status. Invalid text retains current fallback. |
| GetSubmittedInquiries | GET /submitted · InquiriesGetSubmitted | Own rows only. A service principal or missing submitter ID gets an empty array. |
| GetInquiryById | GET /{id} · InquiriesGetById | Reader or owner. Inaccessible and missing return the existing 404 behavior. |
| GetInquiryComments | GET /{id}/comments · InquiriesGetComments | Oldest first. Readers see internal comments, owners see public only, others get 404. Keep the reader’s empty list. |
| SubmitInquiry | POST root · InquiriesSubmit | InquiriesWrite, server-derived submitter, initial New status and 200. |
| UpdateInquiryStatus | PATCH /{id}/status · InquiriesUpdateStatus | InquiriesWrite, typed validation, 404 when missing, illegal transition maps to 422. |
| AddInquiryComment | POST /{id}/comments · InquiriesAddComment | InquiriesWrite, server-derived author, validated content, correct 201 body and Location. |

## Phase 4 · Simplify data access and prove event delivery

### 4.1 · Convert reads one at a time

**PR 05** · After 3.4 · Checks include Feature, HTTP, Database

- [x] **4.1.1** Move GetInquiries filtering, ordering and projection from the repository into its handler. Use the scoped, tenant-aware context. Compare generated SQL and exact responses on small and large tenants. Preserve the existing unpaginated contract.
- [x] **4.1.2** Move GetSubmittedInquiries and GetInquiryById separately. Apply submitter and tenant restrictions, preserve permission and not-found semantics, project only required columns and keep public DTO privacy.
- [x] **4.1.3** Replace the GetComments controller’s second message with one query carrying trusted reader and submitter information. Check the tenant-filtered parent for non-readers. Remove client control over internal visibility. Test all outcomes from the matrix.
- [x] **4.1.4** Port query repository assertions to PostgreSQL tests, retain shared methods still needed on writes, and remove only unused methods. Compare row counts, round trips, allocations and p95 with identical seeds. Investigate regressions before merging.

**Acceptance** · All four reads pass fixed response and tenant cases. No handler chains another handler. A paginated summary API is a separate future feature.

### 4.2 · Protect recipients before changing publication

**PR 06a** · After 4.1 · Checks include Feature, Delivery

- [x] **4.2.1** Resolve the trusted tenant before constructing the comment fact. Verify a same-tenant parent, set TenantId before raising the event and test equality from factory to persisted row and outgoing payload. Keep the existing interceptor as defense in depth.
- [ ] **4.2.2** Trace the real permission resolution for `inquiries.read` and `inquiries.manage`. Test internal, staff-authored, submitter-authored and anonymous cases through SSE, email and in-app paths. Confirm internal content never reaches the submitter.
- [x] **4.2.3** Verify EmailVerifiedEvent with nullable tenant metadata. Require a trusted tenant context, reject mismatches and test repeated delivery and pooled context reuse. Never broaden an unresolved lookup across tenants.
- [x] **4.2.4** Record the behavior for all four enabled-module combinations. Proposed default when Notifications is disabled is successful submission with no promise of later notification. Keep already accepted work recoverable. Resolve any conflicting product requirement before cutover.

**Acceptance** · Tenant and recipient tests pass with two real tenants. If a confirmed isolation defect appeared in phase 1, land that narrow repair earlier and run these tests again here.

### 4.3 · Prove durable delivery and replay safety

**PR 06a** · After 4.2 · Checks include Delivery, Database

- [x] **4.3.1** Inspect resolved Wolverine destinations and generated transaction middleware with production-equivalent durability. General sender and listener policies in the pinned version exclude local queues. Explicitly persist required work. Allow refetchable SSE hints to remain best effort.
- [x] **4.3.2** Prove one durable in-app effect per tenant, event, recipient and kind. If storage cannot enforce it, add a separate backward-compatible Notifications receipt or uniqueness migration and commit the receipt with the effect. Test partial success for two admins.
- [ ] **4.3.3** Verify retries and redrive after email failure. Use fake providers and idempotency keys where supported. Document the duplicate window after external acceptance. Test a process restart, expired claims, two workers and replay without duplicate durable effects.
- [ ] **4.3.4** Run the previous producer against the upgraded consumers before changing the producer. Record pending-work inspection and restoration commands for the target environment. Keep additive database changes compatible with the prior build.

**Acceptance** · Failed siblings recover independently. Captured work survives restart with the correct tenant. The prior producer still works. Approve the consumer change before activating the new publisher.

### 4.4 · Establish one transaction and one publisher

**PR 06b** · After 4.3 · Checks include Delivery, Feature, Database

- [x] **4.4.1** Verify the actual bridge from AggregateRoot.DomainEvents to Wolverine. If the current path proves atomic and reliable, retain it and document the single owner. Otherwise implement the explicit InquiryEventWriter described below and replace the three translator handlers in the same cutover.
- [x] **4.4.2** Build each outgoing record once from the matching domain fact and known data. Preserve EventId and OccurredAt across retries. Take the authenticated tenant from the trusted scope. Reject unhandled facts before clearing a collection.
- [x] **4.4.3** Use the scoped InquiriesDbContext. Choose verified automatic transaction middleware or explicit outbox enrollment with the EF execution strategy. Avoid competing commits. For explicit enrollment, save rows and durable intent inside one transaction, commit, then flush.
- [x] **4.4.4** Exercise rollback before commit, failure after commit before dispatch, restart and redelivery. Verify the outgoing record and business write share a transaction. Check no duplicate registration or stranded old domain messages remain.

**Acceptance** · From a real HTTP request, rollback yields neither row nor notification. A successful commit can recover required work after a forced restart. No manual event publication is used in this proof.

### 4.5 · Convert writes and remove obsolete repositories

**PR 06b** · After 4.4 · Checks include Feature, Delivery, HTTP, Database

- [x] **4.5.1** Move SubmitInquiry to direct add and the verified publication path. Use actual creation time and configured admin recipients. Keep the HTTP response and validation unchanged.
- [x] **4.5.2** Use AsTracking for UpdateInquiryStatus, call Inquiry.TransitionTo once and avoid a redundant Update. Test simultaneous writers. If duplicate transitions are possible, choose and test a concurrency policy in a separate behavior change.
- [x] **4.5.3** Convert AddInquiryComment using the authorized parent and trusted tenant. Retain AuthorName and IsInternal. Convert EmailVerifiedInquiryLinkHandler to a tracked, scoped query and preserve existing links.
- [x] **4.5.4** Port mapper and repository tests, search all callers, then remove IInquiryRepository, InquiryRepository, IInquiryCommentRepository, InquiryCommentRepository and their DI registrations. Re-run code generation, all message routes and the real submission-to-notification tests.

**Acceptance** · No repository references remain unless a documented reusable responsibility was retained. Each operation has one persistence owner. All three facts reach only their intended recipients.

### Event map for PRs 06a–07

| Local fact | Public record | Notifications targets with both modules enabled |
|---|---|---|
| InquirySubmittedDomainEvent | InquirySubmittedEvent | InquirySubmittedInAppHandler, InquirySubmittedNotificationHandler, InquirySubmittedSseHandler |
| InquiryStatusChangedDomainEvent | InquiryStatusChangedEvent | InquiryStatusChangedNotificationHandler, InquiryStatusChangedSseHandler |
| InquiryCommentAddedDomainEvent | InquiryCommentAddedEvent | InquiryCommentAddedInAppHandler, InquiryCommentAddedNotificationHandler, InquiryCommentAddedSseHandler |

For the explicit writer path, place InquirySubmittedMapper, InquiryStatusChangedMapper and InquiryCommentAddedMapper in their respective features and InquiryEventWriter in Messaging. Keep domain facts in Domain/Events. The sole inbound Identity path stays in EventHandlers/Identity. Email or in-app delivery depends on configured recipients. Eight handler matches do not imply eight sends.

**Exit and recovery.** If a required effect is lost, duplicated or sent to the wrong tenant, stop the affected write path, preserve the pending records, restore the last compatible publisher and consumers and reconcile by tenant and EventId. Replay only after receiver deduplication has been proved. Never clear queues as a rollback strategy.


## Phase 5 · Extract contracts and decide whether to expand

### 5.1 · Test compatibility before switching assemblies

**PR 07** · After 4.5 · Checks include Delivery, Boundaries

- [ ] **5.1.1** Capture the three v1 records’ names, required fields, nullability, timestamps, defaults and raw transport headers using synthetic values. Identify the actual serializer and routing lookup. Check whether any persisted name includes an assembly identity.
- [ ] **5.1.2** Write an old-to-new and new-to-old replay test with the same stored envelopes and real dispatch. Cover retry, scheduled and dead-letter recovery. Include local request and domain-message identities if queued.
- [x] **5.1.3** Choose a reversible release path. If the old and new readers cannot coexist, add a tested compatibility reader or coordinate a quiesced drain with proven recovery. Leave events in Shared.Contracts if neither is safe.

**Acceptance** · A rollback build can process newly written messages or an explicit coordinated cutover has been rehearsed. Otherwise defer the move, record the exception and keep the known-good contract assembly.

### 5.2 · Switch consumers and documentation discovery

**PR 07** · After 5.1 · Checks include Boundaries, Delivery, HTTP, Docs

- [x] **5.2.1** On the compatible path, add `api/src/Modules/Inquiries/Wallow.Inquiries.Contracts/Wallow.Inquiries.Contracts.csproj`. Reference Wallow.Shared.Contracts for the IntegrationEvent base. Keep the old v1 namespace Wallow.Shared.Contracts.Inquiries.Events. No reverse reference is allowed.
- [x] **5.2.2** Move the three event files once into Events. Update Wallow.slnx, Wallow.Inquiries, Wallow.Notifications.Application, API documentation and affected tests. Rebuild all consumers. Keep HTTP DTOs, local requests, domain facts and EF types in the runtime.
- [x] **5.2.3** Include the distinct event assemblies in AsyncApiEndpointExtensions. Verify EventFlowDiscovery still recognizes Inquiries as the owner. Check /asyncapi/v1.json and /asyncapi/v1/flows against the handler names in phase 4. Do not register event-only assemblies as handler sources.
- [x] **5.2.4** Extend public contract, shared dependency and AsyncAPI tests. Prove 3/2/3 handler matches, no duplicate CLR event definitions and correct visibility with Notifications disabled. If extraction was deferred, run these checks against the retained library and skip the physical move.

**Acceptance** · Every enabled consumer resolves exactly one record type. Contract attribution, stored-message replay and the rollback path pass. Any deferred work has an explicit prerequisite to revisit.

### 5.3 · Make the pilot repeatable

**PR 08** · After 5.2 · Checks include Navigation, Boundaries, Docs

- [x] **5.3.1** Update the Inquiries README, api/AGENTS.md, module creation guide, messaging guide and the handler assembly instructions. Explain the mixed layouts, how to locate an operation and which tests apply. Keep the root instructions short.
- [x] **5.3.2** Use GetInquiries as the read example and UpdateInquiryStatus as the write example. Document where validators, shared invariants, inbound facts and transactional effects live. Keep a single authoritative rule per concern.
- [x] **5.3.3** Extend scripts/wallow-navigate.py and its fixtures where needed for partial actions, explicit mappers and event writers. Show when publication is unverified. Check static and instance handlers, SDK aliases and the seven route IDs.
- [x] **5.3.4** Trial a small read/write template on a disposable branch. A second run must not overwrite files or duplicate registration. Keep it only if it reduces setup work on the pilot and the next module. Avoid generating unused validators, services or contracts.

**Acceptance** · A contributor can find the owner and tests with a route or message name. A clean example follows the approved structure and passes checks without new architecture documentation for every feature.

### 5.4 · Release the pilot or keep the useful subset

**PR 08** · After 5.3 · Checks include Release

- [ ] **5.4.1** Repeat the phase 1 tasks and the PR 04 navigation check. Compare correctness, time to correct edit, irrelevant files opened and first-pass test results. Compare SQL, rows, p95, allocations, queue age, redelivery and duplicate effects under the same workload.
- [ ] **5.4.2** Exercise an upgrade and a rollback using disposable data, mixed producer and consumer versions where supported, both module flags and the old generated client. Verify no pending work is lost.
- [ ] **5.4.3** Record a decision and its evidence. Proceed if navigation improves on at least two tasks, first-pass correctness holds, runtime stays within the baseline tolerance agreed before the trial and all safety checks pass. Otherwise keep only the proven changes and list the unresolved issues.

**Acceptance** · A reviewer can see the evidence for proceeding, pausing or reverting. Mark later phases as deferred if the pilot does not pass. Starting those tasks requires a decision to proceed.

**Exit and recovery.** Revert incompatible contracts as a coordinated producer, consumer and documentation change. Retain stable message identifiers. A failed contract extraction does not require undoing feature colocation.

## Phase 6 · Apply the pattern to Branding

**Repeatable procedure for phases 6–8.** For each module, inventory all live operations, public symbols, consumers, migrations and flags first. Port characterization tests, then move code while holding behavior steady. Switch project references, registry, controller mapping, DI, test descriptors and discovery together. Verify empty and populated database upgrades. Extract externally consumed contracts only after the replay process in 5.1. Keep one rollback revision per module. A large module can retain a separate domain assembly when its tests demonstrate that the boundary earns its cost.

### 6.1 · Prove Branding’s ownership and fallback rules

**PR 09** · After 5.4 · Checks include Branding, HTTP

- [ ] **6.1.1** Pin GetBranding, UpsertBranding and DeleteLogo. Exercise OrganizationClientsManage, unknown clients, wrong organization, disabled Branding, reserved display names and pending or unavailable logos.
- [x] **6.1.2** Trace Identity registration and deletion events, client directory lookups, IClientBrandingProvider reads and Storage presigning. Test the authorize-context fallback before the branding record exists.
- [x] **6.1.3** Replay registration with the event’s organization differing from the ambient scope. Confirm service accounts create no branding row, retries preserve existing values and a real update invalidates cached misses.

**Acceptance** · Three route fixtures and inter-module tests protect client ownership and fallback. No Branding code reaches OpenIddict or Identity persistence.

### 6.2 · Migrate Branding and check the second example

**PR 10** · After 6.1 · Checks include Branding, Boundaries, Database, Release

- [x] **6.2.1** Move the three actions into feature folders in Wallow.Branding. Keep orchestration services when they share real ownership, cache or storage behavior. Preserve the branding schema and optional flag.
- [x] **6.2.2** Audit IClientBrandingProvider and ClientBrandingUpdatedEvent consumers. Update the owner contract boundary and Identity references together if compatible. Preserve uncached display-name reconciliation on replay.
- [x] **6.2.3** Update BrandingIdentitySeamTests for the new layout, including a failing OpenIddict reference fixture. Check cache invalidation after upsert, deletion and registration. Run the identity-client and logo journeys before sign-off.
- [ ] **6.2.4** Compare the pilot template with these operations. Remove assumptions specific to Inquiries. Confirm a second developer can use the examples without importing a neighboring runtime.

**Acceptance** · Branding and Identity run in different project layouts without API or ownership drift. Roll back Branding with its provider and event consumers if lookup or invalidation regresses.

**Exit and recovery.** If a cache or authorization check fails, restore Branding and its compatible consumer build. Reconcile from durable state and rerun denied-access cases before advancing.

## Phase 7 · Migrate Storage and Notifications

### 7.1 · Characterize Storage and its public surface

**PR 11** · After 6.2 · Checks include Storage, HTTP

- [x] **7.1.1** Record bucket, file, settings, local transfer and presigned operations from actual routes. Capture object-key construction for multipart and presigned uploads. Verify tenant isolation, quotas, file status, rejected content, expiry and deletion.
- [x] **7.1.2** Inventory IStorageProvider, StorageObjectInfo, UploadResult and UploadFileCommand callers. Preserve the current shared upload command until every caller is migrated. Verify the Branding logo flow.
- [x] **7.1.3** Exercise completion twice and after a process restart. Record how pending and rejected files affect quota. Test local storage and a disposable S3-compatible backend, using controlled scanner outcomes.

**Acceptance** · Both transfer paths and cross-module callers have working fixtures. Retrying completion cannot duplicate a file or consume quota twice.

### 7.2 · Migrate Storage in independently tested slices

**PR 11** · After 7.1 · Checks include Storage, Boundaries, Database, Release

- [x] **7.2.1** Move bucket and file metadata reads first, then settings and lifecycle commands. Preserve tenant-prefixed paths, authorization, query semantics, response headers and the storage schema.
- [x] **7.2.2** Move multipart upload and presigned issue/complete operations as separate review units. Keep backend adapters and scanning policy shared within Storage. Preserve the two key-building paths and existing object names.
- [x] **7.2.3** Switch the module project and contract references under the common procedure. Verify existing signed URLs and stored object references remain usable. Test rollback against objects written by the new build.

**Acceptance** · Both storage backends pass the same tenant and quota assertions. Existing files remain readable. Do not rename, recopy or delete stored objects for the project move.

### 7.3 · Separate notification features from delivery services

**PR 12** · After 7.2 · Checks include Notifications, Delivery

- [ ] **7.3.1** Inventory in-app queries, read state, preferences, push devices, tenant push settings, SSE, delivery events and delayed jobs. Capture handler counts and event IDs for all current producers, including the eight Inquiries consumers.
- [x] **7.3.2** Move read and preference features first. Keep recipient selection in event handlers. Keep validation, provider choice and persistence in scoped channel services. Preserve independent device retries and persist in-app notifications before sending live hints.
- [x] **7.3.3** Test disabled channels, muted preferences, public and internal comments, user and staff recipients, provider failure, retry exhaustion and a failed device alongside a healthy device.

**Acceptance** · Feature behavior and recipient selection match the baseline. The existing prohibition on nested handlers remains enforced without new exceptions.

### 7.4 · Switch Notifications registration and scheduled work

**PR 12** · After 7.3 · Checks include Notifications, Boundaries, Delivery, Database, Release

- [x] **7.4.1** Consolidate the runtime using the common procedure. Keep the notifications schema. Audit NotificationCreatedEvent and Delivery records separately so every producer and consumer still resolves one type.
- [x] **7.4.2** Inventory scheduled Hangfire method and assembly names plus persisted Wolverine messages. Prove old jobs run after cutover, or keep a compatible entry point until drained. Repeat this for rollback.
- [ ] **7.4.3** Exercise the Inquiries, Identity and channel delivery suites. Compare backlog age, retry counts, stale deliveries, duplicate persistent effects and active connections before switching additional instances.

**Acceptance** · Every expected handler is discovered and retryable work is recoverable. Rolling back an instance leaves all accepted jobs accounted for.

**Exit and recovery.** Preserve old storage keys, queue contents and job identities. If a consumer cannot resolve accepted work, pause its delivery, restore a compatible reader and reconcile before resuming. Never mass-retry external notifications without effect-level checks.

## Phase 8 · Reorganize Identity last and close the rollout

### 8.1 · Protect the identity protocol boundary

**PR 13** · After 7.4 · Checks include Identity, HTTP

- [ ] **8.1.1** Review the Identity OIDC decision and enumerate real route and SDK operations, including protocol endpoints that do not appear in the public OpenAPI snapshot. Capture the existing login, approval, recovery and revocation journeys.
- [ ] **8.1.2** Build a test matrix for authorization code with PKCE, consent, redirect URI validation, client credentials, refresh, userinfo, logout, audience, revoked access and tenant override rules. Record actual HTTP and protocol errors.
- [ ] **8.1.3** Verify setup, roles and scopes, last-owner protection, membership state changes, MFA enforcement, lockout, client registration and telemetry ownership. Exercise upgrades with existing seeded data and active synthetic sessions.

**Acceptance** · Protocol tests cover both permitted and rejected cases. Identity remains the core module. Optional-module assumptions cannot accidentally disable login.

### 8.2 · Recheck API keys inside Identity

**PR 13** · After 8.1 · Checks include Identity, Key access, Boundaries, Database

- [ ] **8.2.1** Reuse the Identity merge evidence. Verify that Identity alone owns key issuance, listing, revocation and validation. If the change is still pending, coordinate with its owner before moving those files. Avoid creating another runtime, registry entry, Contracts project or migration for ApiKeys.
- [ ] **8.2.2** Confirm `POST` and `GET /v1/identity/auth/keys` and `DELETE /v1/identity/auth/keys/{keyId}` still map to ApiKeysCreateApiKey, ApiKeysListApiKeys and ApiKeysRevokeApiKey. Check ApiKeyManage, scope limits, tenant access and one-time secret display. Preserve generated client calls and never log the full key.
- [ ] **8.2.3** Exercise X-Api-Key handling before and after the Identity layout change. Missing or blank headers pass through, invalid keys produce the existing 401 when enabled. Verify valid scoped claims, mixed bearer and key requests, tenant selection, expiry, revocation and organization deletion. Retest login with the approved key feature setting.
- [ ] **8.2.4** Run the migration worker on fresh and populated databases, verify the effective history schema for each context and repeat the upgrade. Test existing synthetic keys, cache misses, cache outage after a write, replay and stale cache after revocation. Check the previous compatible build against the resulting state.

**Acceptance** · Existing valid keys retain only their intended access. Revoked keys stay revoked and ordinary authentication still works. The registration and persistence checks pass without recreating a standalone ApiKeys module.

### 8.3 · Move Identity capabilities in small reviews

**PR 13** · After 8.2 · Checks include Identity, Key access, Boundaries, Database, Delivery

- [ ] **8.3.1** Move setup, profile, role, user and scope capabilities first. Retain the existing service and policy boundaries where shared. Verify seed reruns are idempotent and preserve scope IDs.
- [ ] **8.3.2** Move organization membership, invitations, enrollment and client management next. Preserve public directory and user contracts. Verify registration transactions, branding fallback, observability reconciliation, revocation and delayed consumers.
- [ ] **8.3.3** Move account, session and MFA operations separately, then review authorization, token, userinfo and logout controllers last. Keep OpenIddict ownership, registered redirect behavior and external error shapes intact.
- [ ] **8.3.4** Review whether Identity should retain a distinct Domain assembly. Keep the ASP.NET Identity type exception narrowly scoped. Switch the registry, migrations, error catalogs, authorization-test source paths and all contract consumers only after the preceding reviews pass.

**Acceptance** · Prior and new clients complete the same protocol flows. Other modules access Identity through claims or approved contracts. No new bypass, privilege expansion or loss of revocation occurs.

### 8.4 · Rehearse release and retire temporary rules

**PR 14** · After 8.3 · Checks include Release, Docs

- [ ] **8.4.1** Run all module and cross-module tests, SDK and browser journeys, previous-to-current database upgrades, rollback and restart with queued work. Compare route, policy, message and registry inventories to approved changes.
- [x] **8.4.2** Remove a legacy assembly assumption only after its last caller and test have migrated. Remove compatibility readers only after checking old messages, jobs and supported rollback builds. Keep justified exceptions visible and covered.
- [ ] **8.4.3** Refresh ADRs, developer and module guides, generation examples, API instructions, navigation tests and CI. Verify a fresh checkout can add one ordinary read and one invariant-protected write using local examples.
- [ ] **8.4.4** Record the deployed or accepted revision for each module, test results, outstanding defects and accepted exceptions. Update this plan’s status to completed only when the chosen scope and safety checks are finished. If replaced, mark it superseded and link its successor.

**Acceptance** · The repository itself explains and enforces the selected conventions. The final review identifies the last rollback build and the evidence required to retire it.

**Exit and recovery.** Restore the previous compatible Identity build if protocol failures, tenant leakage or revocation regressions appear. Preserve signing configuration, ledger history and shared message compatibility. Do not rotate credentials or rewrite user data as a side effect of a code-layout migration.


## Verification commands and evidence

Run from the repository root with disposable services. Setup is the prerequisite for the other checks. Retain the test count and result for each affected suite. A tool failure or a suite that discovered no expected tests is not a pass.

| Checks | Run or inspect |
|---|---|
| Setup | Use the pinned SDK from `api/global.json` and Node and pnpm pins. Run `pnpm install --frozen-lockfile`, `dotnet tool restore`, `dotnet restore api/Wallow.slnx` and `dotnet build api/Wallow.slnx --no-restore`. |
| Navigation | Run `python3 scripts/ci/test_wallow_navigate.py`, `scripts/wallow-navigate.py check`, `scripts/wallow-navigate.py http inquiriesSubmitMutation` and `scripts/wallow-navigate.py message InquirySubmittedEvent`. Record any approved operation-count change. |
| Boundaries | Run `./scripts/run-tests.sh arch`, `./scripts/run-tests.sh shared` and `./scripts/run-tests.sh api integration`. Inspect test discovery and generated handler compilation. |
| Feature | Run `./scripts/run-tests.sh inquiries`, `./scripts/run-tests.sh inquiries integration` and `./scripts/run-tests.sh api`. Use the existing PostgreSQL fixture for translation, ordering, isolation and tracking. |
| HTTP | Run API integration tests and the repository’s `.github/actions/openapi-document/action.yml` comparison with disposable PostgreSQL. Then run `pnpm check:generated`. The latter verifies TypeScript against the committed snapshot only. |
| Database | Run `./scripts/run-tests.sh migrations` and the affected module’s database cases. After step 3.1 run `dotnet ef migrations has-pending-model-changes --project api/src/Modules/Inquiries/Wallow.Inquiries --context InquiriesDbContext`. Use the repository migration worker against disposable baseline and empty databases. Adapt project and context names for later modules. |
| Delivery | Run `./scripts/run-tests.sh notifications`, `./scripts/run-tests.sh api integration` and `./scripts/run-tests.sh integration`. Exercise the restart and fault cases in a host using release-equivalent durability. Compare both development AsyncAPI endpoints and inspect actual durable effects. |
| Branding, Storage, Notifications | Run the named module with `./scripts/run-tests.sh branding`, `./scripts/run-tests.sh storage` or `./scripts/run-tests.sh notifications` and the full integration tier. Include the relevant browser or API journey. |
| Key access | On the merged branch, use Identity and API integration suites. Confirm discovery of the moved management, middleware, tenant, cache and revocation tests. Run `./scripts/run-tests.sh apikeys` only for a pre-merge comparison if that test target still exists. Compare both authorization and migration results. |
| Identity | Run `./scripts/run-tests.sh identity` and `./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration`. Repeat issuer, audience, login, token, MFA, consent, revocation, membership and tenant tests against the host. |
| Docs | Run `./scripts/docs-serve.sh --build-only` then `pnpm --filter @bc-solutions-coder/testing test:docfx`. Confirm the generated API pages still include intended public types and exclude implementation details. |
| Release | Run a clean build, `dotnet format api/Wallow.slnx --verify-no-changes`, `./scripts/run-tests.sh all` and `pnpm check`. Repeat affected HTTP, delivery, database, navigation and Docs checks. Include a rollback rehearsal and review the release evidence. |

### Review record

Copy this short record into each review. Keep tenant data and credentials out of logs and attachments.

- Scope and revision, completed task IDs, evidence links and deferred decisions.
- Modules, features, contracts, subscribers and database objects changed.
- Test commands, counts, failed or skipped checks and baseline comparisons.
- Public contract diff, tenant and access-control proof, queue and migration compatibility.
- Last known-good producer, consumer and worker builds, rollback trigger and rehearsal outcome.

### Repository entry points

- [Module registry](../../../api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs), [API composition](../../../api/src/Wallow.Api/WallowModules.cs), [handler discovery and durability](../../../api/src/Wallow.Api/Program.cs) and [AsyncAPI registration](../../../api/src/Wallow.Api/Extensions/AsyncApiEndpointExtensions.cs).
- [Architecture tests](../../../api/tests/Wallow.Architecture.Tests), [Inquiries](../../../api/src/Modules/Inquiries), [Inquiries tests](../../../api/tests/Modules/Inquiries) and [handler separation](../../../api/tests/Wallow.Api.Tests/Integration/MultipleHandlerSeparationTests.cs).
- [Module creation](../../architecture/module-creation.md), [messaging](../../architecture/messaging.md), [database migrations](../../development/database-migrations.md), [Identity ADR](../../adr/0001-identity-behind-the-oidc-seam.md) and [test runner](../../../scripts/run-tests.sh).
