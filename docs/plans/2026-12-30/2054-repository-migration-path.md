**status: superseded**

Use the [architecture transition plan](2115-architecture-transition.md) for the current goal and task order. This broader review remains available for evidence and examples.

# Wallow migration path and reusable feature template

**Start with delivery safety, then prove the template on one read.** Keep Wallow as a modular monolith. The most useful unit of work is a business operation with a named owner, a public entry point and a test a developer can find. A project boundary earns its cost when it protects a contract, a dependency rule or an independently operated process.

This follows [the pilot plan](1817-modular-vertical-slices.md) at [#443](https://github.com/bc-solutions-coder/wallow/pull/443) (`ddb4f94b`). It covers the remaining work, including release evidence still owed by the pilot. The review at the end separates standards from functional acceptance. No new deployment topology, public API, database change or permission decision is approved by this plan. All work items below are proposed. API keys remain inside Identity as established in [#440](https://github.com/bc-solutions-coder/wallow/pull/440).

## Start here

1. **Reviewers** should start with P1 and P2. Hold rollout of new inquiry delivery until recipients and preferences are correct. Fixes can proceed independently of the layout work.
2. **Feature authors** should copy the worksheet below and open one sibling operation and its tests. A production change should fit one purpose. Use a separate change for new policy, a schema change or a contract change.
3. **Identity maintainers** own I0–I12. Prepare the baseline now. Try only `ScopesList` first, keeping the four projects intact. Continue only if the evidence supports proceeding. Other owners can finish shared work without touching Identity.
4. **Maintainers of the starter kit** should test installation from a packed dependency and a clean checkout. Success means a new contributor can find and change a read and a write without a guided tour.

## What remains

The registry contains five business modules. The API solution has 23 source projects, including nine module projects, seven Shared projects and seven hosts or support projects. The repository also ships three apps and 15 workspace packages. Moving every folder would erase meaningful boundaries.

| Area | Observed at the review revision | Next action | Leave alone by default |
| --- | --- | --- | --- |
| Inquiries | 7 actions, runtime plus contracts | Verify visibility, writes and 3 published facts | v1 payloads and identity, DB schema |
| Notifications | 19 actions, 8 inquiry delivery handlers | Verify consent, targeting, retry and recovery | Channel providers, inbox names and persisted jobs |
| Branding | 3 client branding actions | Prove replacement safety and cache ownership | Organization branding belongs to Identity |
| Storage | 18 SDK actions plus 2 signed file actions | Test authorization, streaming and object lifecycle | Provider interfaces and existing shared upload contract |
| Identity | 109 SDK operations, 7 OIDC verb/path pairs and 1 development action | Work by capability under existing owners and keep protocol adapters together | ASP.NET Identity domain exception, OpenIddict, API keys, core registration |
| Shared and hosts | 14 projects outside business modules | Reduce leaked business policy, enforce discovery and test startup | Transport, deployment and database responsibilities |
| Apps and packages | 3 consumers, 15 packages | Trace user journeys to endpoints and verify exports | Route systems, generated code boundaries and published entry points |

**Counting rule.** 156 OpenAPI operations plus 10 additional controller verb/path pairs gives 166. The latter include GET and POST on one userinfo method. The SDK is a client contract, not an exhaustive route table. The counts exclude framework, host and gateway endpoints. Trace `/connect/revocation`, discovery and signing keys through OpenIddict. Also exercise `/events`, `/hubs/realtime`, `/alive`, health, dashboards, OpenAPI, development AsyncAPI, the gateway and proxy paths. Match path bases and environments. Recompute against the exact merge revision.

**Sequence.** A1–A3 protect the active submission path. A4 addresses an inherited risk before copying the service example. G1–G2, I0 and inventories can run alongside that work. Close A5 before scaling the pattern. B, C and H can proceed separately. The first I1 read depends on G1, I0 and A5. Verify affected apps with each backend change. Run U and D across the whole stack before declaring the migration complete. Dependencies below describe merge order. Separate reviews can run in parallel.

**Rollback rule for every item.** Record the last compatible SHA, deployment configuration and queue state before switching. For file-only changes redeploy that revision and compare the same probes. Never roll back a security fix to regain the old layout. If state or delivery changed, pause writes, retain durable messages and old readers, reconcile committed state and drain or replay only with a compatible consumer. Use forward repair when the old build cannot safely read current state. A flag can change routing without resolving queued work.

## How to choose a boundary

| Question | Default | Signal that a different choice is justified |
| --- | --- | --- |
| Who owns a decision? | Place the rule in the module that may change it. Put a transition on the aggregate. | The caller needs an immediate authoritative answer from a different owner. Use a narrow query contract. |
| How much structure does this use case need? | One partial action and its focused test. Add a query or command when the operation benefits from a distinct execution path. | A shared service already owns caching, external I/O or an application policy. Keep it and avoid a forwarding handler. |
| Does another module need to react? | Keep a local domain fact private until a real independent consumer exists. | Publish a versioned fact after the producer can persist the change and the delivery intent atomically. |
| Where does an interface live? | Keep a private implementation local. Export only the stable input, outcome and failure semantics another owner needs. | A genuine provider variation, test boundary or stable public consumer warrants an interface. |
| Does a module need a new project? | Keep one runtime for a new business module, plus tests. | Add contracts for a real external consumer. Preserve existing domain isolation if merging would weaken enforceable constraints. |
| Is a rewrite necessary? | Preserve a working boundary. | A measured improvement in navigation or a concrete defect justifies a change. Stop if the proposal only changes names. |

## Work breakdown

Each item can span multiple small PRs. The owner and dependencies apply to all its tasks. The last task defines the evidence to collect. Unchecked boxes indicate future work, including checks to repeat on the accepted build.

## Phase 1 · Protect behavior before reuse

### A1 · Target inquiry comments to the intended session

Notifications and API · Start now · P1 and P3

- [ ] **A1.1** Add an integration case through the handler and Redis subscriber. Subscribe two connections for user U in tenants A and B and one for V in A. Send a public staff reply to U in A. Assert exactly the A/U connection receives the payload. Cover missing or mismatched producer tenant and an unsubscribed connection.
- [ ] **A1.2** Use the existing tenant channel with `envelope with { TargetUserId = message.SubmitterUserId.Value.ToString() }` for the linked-submitter branch. Verify `ShouldDeliver` filters the other user. Inspect sibling SignalR and in-app notifications for the same audience assumption. Preserve deliberately global events.
- [ ] **A1.3** Record the audience decision for internal comments and staff who submitted an inquiry. Test ordinary submitter, staff reader, dual-role user and guest across HTTP, email, in-app and SSE. Capture allowed fields as well as recipient counts. Block delivery of private content until resolved.

### A2 · Respect email preferences

Notifications · Start now · P2

- [ ] **A2.1** Use a fake email provider with the real handler, preference checker and persistence. Exercise a linked user with no setting, global email mute, inquiry-comment mute, another tenant’s setting, disabled delivery and an internal comment.
- [ ] **A2.2** Supply both the linked user ID and the exact preference key used by settings when building `EmailDelivery`. Require zero send and zero pending email for suppressed cases and one send for the allowed case. Specify guest and self-reply policy separately. Never infer identity from an email address alone.
- [ ] **A2.3** Inspect status and submission mail independently. The v1 status fact lacks a linked user ID. Decide service mail versus preference-controlled delivery before extending it. Simulate provider acceptance followed by a crash, retry and redrive. Record the external duplicate window and any provider idempotency support.

### A3 · Prove status concurrency and atomic delivery

Inquiries · Start now · P4

- [ ] **A3.1** Use two scopes and PostgreSQL contexts for the same inquiry. Synchronize after both reads and before either save. Try identical and competing valid transitions. Record final status, request results, IDs of distinct committed facts and inbox counts per handler.
- [ ] **A3.2** If stale writes win, separate a concurrency decision from the layout PR. Prefer one successful transition and an explicit stale outcome with no second fact. Decide how this maps to existing HTTP errors before changing the response. Test rollback, transient database failure and cancellation.
- [ ] **A3.3** Simulate failure after commit and before flush. Confirm a replacement process can recover pending work. Match persisted state and facts before resubmission. A retried HTTP command can create a distinct event even if a consumer handles duplicate event IDs safely.

### A4 · Protect stored logos

Branding and Storage · Start now · S3

- [ ] **A4.1** Pin the current ownership and cache behavior. Fail replacement upload, save, duplicate insert, concurrent delete and old-object cleanup separately. Assert the last committed logo remains readable after an unsuccessful mutation.
- [ ] **A4.2** Upload under a new key, commit the row and event, invalidate the cache, then clean up the superseded key with retry. For deletion, commit removal of the reference first. Recheck ownership before cleanup. Never remove the winner’s object on a failed retry or uncertain commit.
- [ ] **A4.3** Test an orphaned new object and a failed cleanup. Record repair steps and demonstrate the previous compatible reader can still load the committed key. Keep this behavior change separate from directory moves.

### A5 · Decide whether the pilot can scale

Release owner · After A1, A2, A3, G1, G2

- [ ] **A5.1** Pin the base, candidate, SDK, synthetic dataset, warm-up, flags and a performance tolerance before measuring. Run equivalent list and detail workloads at small and large tenant sizes. Record SQL, round trips, rows, p50, p95, allocations, errors and queue age. Repeat runs. Report measured results and variance.
- [ ] **A5.2** In clean sessions alternate old and new order for three tasks. Find a filter and change its test, trace a transition to its outbox, and identify the recipient policy for a comment. Record time to correct edit, unrelated files opened and first-pass correctness.
- [ ] **A5.3** Run compatible old/new clients, producers and consumers with synthetic envelopes, pending jobs and a populated database. Verify previous reader rollback and two migration runs. Record the supported order explicitly if mixed versions cannot coexist.
- [ ] **A5.4** Require better navigation on at least two tasks, no lower first-pass correctness, runtime within the agreed tolerance and all safety tests passing. Otherwise keep the verified improvements, document the gaps and pause wider conversion. Attach the SHA and CI run to the decision.

## Phase 2 · Make the convention enforceable

### G1 · Make actions and tests discoverable

Architecture and CI · Start now · S1

- [ ] **G1.1** Compare enabled MVC action descriptors, verbs, route patterns, authorization metadata, version and operation IDs with the generated contract and a reviewed list of hidden actions. Exercise the full registry and optional modules disabled. Cover combined attributes on Token and Userinfo. Normalize route constraints without losing verbs.
- [ ] **G1.2** Reconcile 18 unmatched test folders. Branding has all three. Storage has local upload and download, regular download and seven settings actions. Notifications has GetWebPushKeys, RotateWebPushKey, RetireWebPushKey, GetWebPushPublicKey and SetNotificationTypeEnabled. Move focused tests or point to a specific shared suite and test method.
- [ ] **G1.3** Extend `FeatureStructureTests` for each adopted operation. Require one action location and a matching test or validated exception. For dispatched operations check one handler and only the validators actually required. Permit direct service actions. Use symbol or syntax checks for structure rather than counting text matches alone.
- [ ] **G1.4** Demonstrate failures on disposable fixtures for a missing route, orphaned test exception, duplicate handler, forbidden domain reference and sibling runtime reference. Show a direct service action and layered Identity still pass. Run architecture, navigation, handler compilation and module tests.

### G2 · Discover contracts and consumers once

Architecture and API · Start now · S2 and S4

- [ ] **G2.1** Provide a single public contract assembly list through the registry or a companion catalog. Include Shared.Contracts and Inquiries.Contracts. Consume it in AsyncAPI and convention tests. Independently compare it with contract projects on disk. Keep Wolverine handler discovery restricted to enabled runtimes.
- [ ] **G2.2** Test static and instance consumers plus saga steps without double counting. `EventFlowDiscovery` currently scans ordinary handlers with public static binding flags. Compare the static audit handler and instance `ClientBrandingUpdatedHandler.HandleAsync` for the same event. Verify real dispatch separately from the diagram.
- [ ] **G2.3** Add a fixture for an unlisted contract and verify the test fails. Exercise producer off, subscriber off and both enabled. Verify event source attribution, legacy namespace support and no phantom active handlers. Document that durable takeover differs from broadcasting to every process.

## Phase 3 · Finish the four adopted modules

### B1 · Rehearse Inquiries and Notifications together

Inquiries and Notifications · After A5

- [ ] **B1.1** Freeze seven inquiry operations and 19 notification operations. Check list ordering and query counts, ownership on empty comment sets, wrong tenant, anonymous intake, submission telemetry, status and comment validation. Keep the HTTP body, Location, errors and generated symbols stable.
- [ ] **B1.2** Trace submitted, status changed and comment added to three, two and three independent delivery handlers. Exercise full tenant headers, missing tenant, rollback before commit, a failed channel beside a healthy one, retry exhaustion and replay. Verify per-tenant, event, kind and recipient in-app deduplication. A single fact can cause multiple channel deliveries.
- [ ] **B1.3** Run unread count and read-state journeys, preferences, device registration, tenant push settings, VAPID rotation, invalid-device handling, email retries and stream reconnect. Test provider failure and disabled Notifications. Establish that submissions while disabled receive no automatic backfill. Monitor oldest pending work and provider errors.

### B2 · Rehearse Branding and Storage together

Branding and Storage · After A4, A5

- [ ] **B2.1** Test all three client branding operations with missing clients, wrong organization, denied management, disabled Branding and defaults. Verify the client directory, uncached display-name reconciliation and invalidation after registration races. Preserve Identity’s organization-level fallback.
- [ ] **B2.2** Trace buckets, files, multipart and presigned transfer, completion, deletion and seven settings operations. Include signed local GET and PUT. Check method, key, expiry, wrong tenant, cross-bucket access, file size, scanner rejection and duplicate completion. Keep the upload command stable.
- [ ] **B2.3** Exercise local and S3-compatible providers across restart. Reissue process-key local links after restart. Verify stored data remains readable. Replay old `OrphanedObjectSweepJob` and `RetryFailedEmailsJob` names through Hangfire. Retire aliases only after delayed, recurring and retry records and the rollback window have cleared.

## Phase 4 · Assign ownership outside business modules

### C1 · Review public contracts one family at a time

Module maintainers · After G2

- [ ] **C1.1** Inventory HTTP, in-process requests, service ports, integration events and stored job types separately. For each, identify the producer, every consumer, version, tenant source, failure response, replay and compatibility period. Check callers outside the solution before removing a public surface.
- [ ] **C1.2** Start with the 47 event declarations in the two contract projects. Identity has 39, Inquiries 3, Branding 1, Delivery 3 and Notifications 1. The source trace found no direct publisher for EmailSentEvent, SmsSentEvent, PushSentEvent or NotificationCreatedEvent. Verify aliases, configuration and external readers. Do not wire or delete a record on the strength of a text search.
- [ ] **C1.3** Keep shared primitives and genuine multi-owner ports in `Wallow.Shared.Contracts`. Review the client directory, user queries, scope checks, setup, branding, email, storage, rate limiting, presence and realtime ports with their consumers. Keep `UploadFileCommand` compatible. If extraction removes coupling, trial only the Branding event family after B2 and test both Identity consumers.
- [ ] **C1.4** For an extraction, preserve CLR namespace, serialized shape, type and tenant headers. Move producer and consumer references together and keep one definition. Rehearse previous envelopes and reader rollback. Use a compatibility bridge if persisted identifiers include an assembly name. Avoid circular project references and dual publication.

### C2 · Keep shared policy narrow

Shared infrastructure · After G1

- [ ] **C2.1** Review `Wallow.Shared.Kernel` for only common results, errors, identifiers, tenant and domain primitives. Trace uses of Identity permissions and settings before changing them. Keep actual account decisions and module-specific setting definitions with their owner. Reject dependencies back into modules.
- [ ] **C2.2** Keep HTTP binding and problem mapping in `Wallow.Shared.Api`, settings contracts in Kernel and persistence, caching and invalidation in `Wallow.Shared.Infrastructure`. Compare Identity and Storage’s seven settings operations side by side. Preserve distinct keyed services, authorization, tenant/user precedence, defaults, delete and cache behavior. Storage upload limits use tenant policy even when user settings differ.
- [ ] **C2.3** Keep EF tenant isolation, auditing, messaging, resilience and middleware in `Wallow.Shared.Infrastructure.Core`. Keep plugin manifest, permissions and lifecycle in `Wallow.Shared.Infrastructure.Plugins`. Keep scheduling in `Wallow.Shared.Infrastructure.BackgroundJobs`. Test a failed plugin load, a disabled module and deserialization of scheduled jobs. Delete a wrapper only when callers can use the actual owner with the same semantics.

### H1 · Verify composition, schema history and startup

Host and data maintainers · After G1, G2

- [ ] **H1.1** Compare `Wallow.Modules.Registry` with `Wallow.Api/WallowModules.cs`. Keep Identity core, filter optional controller parts and handler assemblies together, and retain the full migration list. Assert disabled routes are absent and inactive handlers do not resolve. Exercise actual authentication, tenant resolution, validation and problem mapping.
- [ ] **H1.2** Test `Wallow.MigrationService/ModuleMigrations.cs` on empty and populated disposable databases. Compare schema, table, history, snapshot, tenant filters and design-time factory per context. Run twice. A directory move must produce no schema change. Run `Wallow.SeederService` twice and verify stable IDs, memberships, scopes and one-time setup.
- [ ] **H1.3** Validate `Wallow.AppHost` dependency order, shared `Wallow.ServiceDefaults`, readiness, liveness, startup, health, trace sampling and shutdown. Check `/events`, `/hubs/realtime`, dashboard access and development-only documents. Exercise restart with active clients and pending work, then boot the last compatible build on the same disposable state.

### H2 · Keep telemetry independently operable

Telemetry and platform · After H1

- [ ] **H2.1** Keep `Wallow.TelemetryGateway` as the existing ingress and control boundary. Pin `/v1/logs`, `/v1/traces`, `/v1/metrics`, `/faro`, operator control, private source maps and metrics. Inspect `GatewayIngress.cs`, `GatewayControl.cs`, `OperatorBoundary.cs` and `RegistryDb.cs`.
- [ ] **H2.2** Exercise correct tenant attribution, bad credentials, stale registration, rotation, rate limits, collector rejection, redaction and private-map denial. Run the gateway suite and relevant cases in `tests/observability`. Compare telemetry emitted by both web apps and server workloads.
- [ ] **H2.3** Disconnect the gateway during an Identity desired-state change. Restore it and confirm convergence and safe reconciliation of duplicates. Verify the operator can roll back the gateway independently of Identity and the SDK.

## Phase 5 · Identity owner handoff

Identity is one core module with four projects today. This is a sequence of small changes for its owner. Keep files in the assembly that owns them during the trial. Distinguish the actor’s organization, the owning organization and platform actions. Counts are verb/path pairs. I1–I11 cover 117 exactly. Split each large group by operation or inseparable journey.

### I0 · Establish the Identity baseline

Identity · Start now

- [ ] **I0.1** Read ADR 0001. Pin API, Application, Domain and Infrastructure versions. Snapshot controller metadata, OpenIddict paths, issuer, claims, cookies, redirects, scope IDs, error catalog, contracts, job type names, migrations and middleware order. Include all three API key operations from #440.
- [ ] **I0.2** Run real login, PKCE, consent, MFA, recovery, logout, refresh, service credentials, token and API key revocation with synthetic sessions. Include cross-tenant and wrong-audience denial. Run tests from both Identity test projects and capture baseline failure shapes without secret values.
- [ ] **I0.3** Trace 39 public Identity events to audit, mail, membership, session revocation, branding and telemetry consumers. Rehearse scheduled pruning of sessions, OpenIddict tokens and invitations. Ensure Application and Infrastructure handler assemblies are both discovered. Get the owner’s decision on the trial before moving files.

### I1 · Prove one read, then six neighbors

Identity · After A5, G1, I0 · 7 SDK

- [ ] **I1.1** Apply the worked `ScopesList` example below alone. Compare the existing controller and GetApiScopes handler. Preserve the query contract and exact DTO order. Repeat the clean-session navigation test before broadening scope.
- [ ] **I1.2** Repeat for Roles.GetRoles, Roles.GetRolePermissions, Users.GetUsers, Users.GetUserById, Users.GetCurrentUser and Me.GetOrganizations. Preserve self versus admin visibility, pagination, permission boundaries and membership filtering.
- [ ] **I1.3** Verify each route with an unauthenticated principal, insufficient permissions, an allowed principal, wrong tenant where applicable and an empty result. Compare SDK diffs. If navigation worsens, keep the deduplicated read and stop folder conversion.

### I2 · Isolate bootstrap and user administration

Identity · After I1 · 7 SDK plus 1 development

- [ ] **I2.1** Move Setup.GetStatus and CreateAdmin together. Exercise a fresh database, simultaneous setup attempts and a second seed. Keep `TestSupportController.CreateIsolatedOrg` as an authorized development adapter. Assert 404 for an authenticated caller outside Development and continued exclusion from OpenAPI.
- [ ] **I2.2** Split Users.CreateUser, ActivateUser, DeactivateUser, AssignRole and RemoveRole by operation. Preserve role assignment restrictions, lockout, audit events, session eviction, ownership and last-administrator safeguards. Re-run with preexisting sessions and confirm no second side effect on retry.

### I3 · Keep organization policy and settings explicit

Identity · After I2, C2 · 21 SDK

- [ ] **I3.1** Split the 14 non-membership Organizations actions into directory reads and creation, archive/reactivate/delete, platform suspension, organization branding, settings and enrollment. Test each allowed transition, tenant boundary, fallback and corresponding audit or notification effect.
- [ ] **I3.2** Migrate the seven IdentitySettings operations as a separate set. Exercise resolved config, tenant and user reads, upserts and deletes with invalid keys, wrong owner, precedence and cache refresh. Keep the Storage registrations separate and rerun both sets.

### I4 · Protect membership and invitation state transitions

Identity · After I3 · 17 SDK

- [ ] **I4.1** Group 12 membership actions around member lists, join/approval, denial/clear, suspension/reinstatement, removal and leaving. Keep transition logic and last-owner rules in one owner. Test concurrent approvals and removal of the last owner, membership audit, session invalidation and access revocation.
- [ ] **I4.2** Move Invitations.Create, GetByTenant, Verify, Accept and Revoke. Exercise expired and reused invitations, wrong-organization access and competing acceptance. Verify exactly the intended membership and mail effects. Reuse the Invitations and Memberships integration suites and test pruning.

### I5 · Separate platform and organization clients

Identity · After I4, B2 · 16 SDK

- [ ] **I5.1** Keep six Clients operations distinct from ten non-telemetry OrganizationClients operations. Test platform administration, organization registration, reads, updates, secret rotation, suspension, reinstatement and deletion. Enforce permitted scopes and redirect rules.
- [ ] **I5.2** Verify one-time secrets never enter logs or lists. Exercise rollback of registration and rotation, application cleanup, uncached branding refresh and queued registration/deletion in reverse arrival order. Check public client directory callers and access revocation.

### I6 · Reconcile client observability

Identity and telemetry · After I5, H2 · 4 SDK

- [ ] **I6.1** Keep EnableObservability, RotateObservability, RevokeObservability and DisableObservability under OrganizationClients. Trace desired state through `TelemetryDesiredChangedEvent` and `TelemetryProvisioningHandler` to gateway control.
- [ ] **I6.2** Test replay, out-of-order delivery, unavailable gateway, client deletion and tenant transfer denial. Confirm stale credentials cannot regain access. Restore service and compare actual registration to latest intent.

### I7 · Keep API keys in Identity

Identity · After I1, H1 · 3 SDK

- [ ] **I7.1** Keep `ApiKeysController` and its operations CreateApiKey, ListApiKeys and RevokeApiKey in Identity. Preserve POST and GET on `/v1/identity/auth/keys` and DELETE on `/v1/identity/auth/keys/{keyId}`, operation IDs, `ApiKeyManage`, subset checks and one-time secret display. No separate registry entry, project, context or migration.
- [ ] **I7.2** Keep `ApiKeyAuthenticationMiddleware` after authentication and before normal tenant resolution. Verify absent/blank pass-through, invalid, expired and revoked credentials, mixed authorization rejection, valid scoped claims, wrong tenant, insufficient scope and organization deletion. Include an actual Inquiries request through the pipeline.
- [ ] **I7.3** Exercise existing synthetic keys through migration, cache miss, cache outage, revocation, stale cache, repeated revoke and rollback. Confirm 204 for repeat successful revocation and 404 for a foreign key ID. Keep key material out of artifacts and diagnostic logs.

### I8 · Registration and account recovery

Identity and Auth · After I2 · 10 SDK

- [ ] **I8.1** Split Account.Register, VerifyEmail, ForgotPassword, ResetPassword, ChangeEmail and ConfirmEmailChange. Preserve opaque responses, expiry, single use, rate limits, tenant binding and mail links under the real Auth base path.
- [ ] **I8.2** Separate SendMagicLink, VerifyMagicLink, SendOtp and VerifyOtp. Test replay, attempt limits, delayed delivery and stale email changes. Verify failed requests neither create sessions nor expose account existence.

### I9 · Interactive sign-in and external providers

Identity and Auth · After I8 · 10 SDK

- [ ] **I9.1** Group Login, VerifyMfaChallenge and SignOut. Retain GetClientTenant and ValidateRedirectUri checks. Test successful flow, lockout, an interrupted MFA challenge, wrong client, invalid return destination and session teardown.
- [ ] **I9.2** Move GetExternalProviders, ExternalLogin, ExternalLoginCallback, CompleteExternalRegistration and ExchangeTicket. Replay a provider callback through the proxy with correlation and cookies. Verify invalid state, repeated tickets, missing cookies and unsafe redirects fail safely.

### I10 · MFA, sessions and consent history

Identity, Auth and Web · After I9 · 13 SDK

- [ ] **I10.1** Split nine Mfa actions into status, enrollment, confirmation, backup codes, disablement, administrator resets and token exchange. Test enforced enrollment, grace period, loss of a factor, lockout, replay and privilege boundaries.
- [ ] **I10.2** Move Session.ListSessions and RevokeSession plus MeAuthorizations.ListConnectedApplications and WithdrawConsent. Exercise existing browser sessions, access token revocation, session eviction, back-channel notifications and stream disconnect. Ensure an unrelated tenant session remains active where required.

### I11 · Verify the OIDC seam last

Identity and relying parties · After I5, I7, I10 · 1 SDK plus 7 OIDC

- [ ] **I11.1** Locate AuthorizeContext.Get and keep Authorization, Token, Userinfo and Logout as protocol adapters. Cover GET and POST authorize, POST token, GET and POST userinfo and GET and POST logout. Preserve OpenIddict ownership of revocation, metadata and key discovery. Retain path-base behavior, cookies, challenge and protocol errors.
- [ ] **I11.2** Use the OAuth2 and Logout integration suites plus Web, Auth and an external relying party. Exercise PKCE, consent denied, redirect mismatch, client credentials, refresh replay, audience, token revocation, front-channel and back-channel logout, slow relying parties and tenant overrides. The old client must still work.

### I12 · Decide on Identity project consolidation

Identity and architecture · After I6, I11, C1

- [ ] **I12.1** Compare the trial with the four-project baseline. Default to retaining the current assemblies when policy isolation, a framework dependency or migration history would otherwise weaken. Document the evidence and stop here if the operating cost of consolidation outweighs the navigation benefit.
- [ ] **I12.2** If approved, prepare a separate switch. Update project references, solution, module class, enabled handlers, API parts, persistent type aliases, validator registration, migrations, factory, seeder, error/permission inventory and architecture source scans together. A hybrid with a separate Domain requires explicit support in `ModuleLayout`, which currently recognizes two layouts.
- [ ] **I12.3** Boot fresh and upgraded databases, compile handlers, validate actual grant and revocation journeys, run two seed and migration passes and exercise old job payloads and sessions. Switch only after I0 evidence matches. Restore the previous registration set together if discovery or authorization changes.

## Phase 6 · Migrate a user journey across clients and packages

### U1 · Make the SDK the compatibility check

API and package owners · After G1

- [ ] **U1.1** Trace an operation from the .NET action to `packages/sdk/openapi/v1.json`, generated SDK, TanStack options or mutation and the consuming route. Compare status, JSON names, nullable members, Location, paging, authorization and problem codes with the old consumer. Keep `packages/api-errors` synchronized.
- [ ] **U1.2** Require zero generated diffs for a layout move. For an approved contract change, regenerate both trees from the running API per `packages/AGENTS.md`, review the snapshot, and test old and new consumers. Keep passthrough and service entry points independent of BFF code. Preserve request-scoped auth, forwarded headers and server-only helpers.
- [ ] **U1.3** Run `pnpm check:generated`, then `pnpm check` and the packed fork smoke test. Confirm published consumers only need available runtime packages. The publication catalog currently lists api-errors, SDK and telemetry as package components. Workspace membership alone does not imply publication.

### U2 · Preserve Web, Auth and the external example

App maintainers · After U1, B1

- [ ] **U2.1** Start in `apps/wallow-web/src/features/inquiries` and trace a read and a comment through route, query key, mutation, invalidation, realtime update and authorization. Keep route files in `src/app/routes`. Preserve a single BFF session store, fresh clients and caches per SSR request, tenant changes and CSRF-protected logout. Repeat for organizations, settings and MFA where relevant.
- [ ] **U2.2** Keep `apps/wallow-auth` login, setup, consent, registration, MFA, invitation and recovery under their existing features. Preserve the original request and every Set-Cookie header through `/v1`, `/connect` and `/.well-known`. Test non-root AUTH_BASE_PATH, safe return URLs, rejection of unsafe redirects and session recovery after a refresh.
- [ ] **U2.3** Keep `apps/minimal-app/src/routes` representative of an external relying party. Check installation outside the workspace and the cross-app Auth → Web journey. Exercise two concurrent users and tenants. Validate cache separation and sign-out without reaching into another app’s private folder.

### U3 · Check every remaining package by responsibility

Package maintainers · After U1

- [ ] **U3.1** Check `auth`, `query` and `navigation` for portable session, cache and route helpers. Keep application policy in features. Review `forms`, `ui` and `styles` with one real form, its validation messages, keyboard behavior and browser build.
- [ ] **U3.2** Check `env`, `utils`, `logger` and `telemetry` for server-only imports, host globals, runtime configuration, safe logging, correlation and redaction. Test browser and Node consumers, including the packed telemetry entry points.
- [ ] **U3.3** Check `config`, `lint` and `testing` for neutral presets, dependency enforcement and fixtures. Compare public exports, publishConfig, Vite entries, declaration builds and consumer resolution. Run the scripts each package actually defines. Preserve generated route trees and generated clients through their generators.

## Phase 7 · Release and hand off the starter kit

### D1 · Rehearse deployment and rollback

Platform and release owners · After B2, I12, U2, U3

- [ ] **D1.1** Verify the root `./wallow` workflow, local Compose inputs, disposable E2E stack, production examples, Docker build contexts, health probes and deployment bundle. Check proxy, direct and Pangolin profiles separately where supported. Never use live credentials or volumes for this rehearsal.
- [ ] **D1.2** Validate CI path filters for affected API, apps, packages, documents and images. Run backend tests, cross-tenant suite, generated checks, consumer builds, E2E, docs and relevant observability cases at the proposed SHA. Distinguish skipped from passing checks. Compare policy, endpoint and event inventories.
- [ ] **D1.3** Deploy compatible readers before writers. Verify one instance, a second instance, restart with pending work, flag changes and rollback. Monitor rejected logins, forbidden access, queue age, retries, duplicates, provider failures, stale registrations and latency. Halt on unauthorized delivery, missing committed work, schema drift or a failed agreed budget.

### D2 · Prove a new contributor can use the result

Maintainers · After D1

- [ ] **D2.1** Give two fresh sessions only the scoped repository instructions, a route or event and the worksheet. Have one add an ordinary read and the other an invariant-protected write on disposable branches. Include a denial test and prove the architecture rule rejects a deliberate violation.
- [ ] **D2.2** Update the owning module README, creation guide, messaging guide, navigation fixtures, fork guide and scoped instructions only where behavior changed. Keep recipes next to working examples. Record any accepted exception, owner and expiry condition. Avoid duplicating the architecture guide in every prompt.
- [ ] **D2.3** Reconcile the original open items, each accepted revision, decision, migration and rollback evidence. Mark a retained assembly or contract as an explicit decision. Close the original plan only when its acceptance criteria have evidence, then update this plan’s status. Do not mark a skipped Identity rollout as implemented.

## Reusable migration worksheet

Copy one block per behavior. Replace the angle brackets. Delete irrelevant rows after recording why. Put the evidence in the PR. A developer starting from a route should be able to find the owning decision and test without searching the entire solution.

```markdown
### <work ID> · <business verb and object>
- Owner and reviewers — <module, client or provider owner>
- Current revision and rollback — <SHA, reversible unit, state compatibility>
- Trigger and outcome — <actor, tenant, action, result, failure>
- Entry → decision → storage → test — <four paths or symbols>
- Shape — <read / state change / service / subscriber / adapter / client>
- Must stay stable — <verb, route, operation ID, policy, DTO, errors, telemetry>
- State — <context, schema, history, tenant filter, invariant, concurrent writer>
- Cross-boundary call — <contract, caller, synchronous failure or delayed reaction>
- Delivery — <event ID, tenant, version, queue, retry, duplicate and replay rules>
- Consumers — <SDK, app feature, service account, job or previous build>
- Explicit exclusions — <policy, schema, performance or unrelated cleanup>
- [ ] Baseline happy path, denial, failure and tenant isolation on the old revision.
- [ ] Change one behavior owner. Update callers, registration and mirrored tests.
- [ ] Prove the forbidden dependency or invalid shape fails its guard.
- [ ] Compare contracts, generated output and effects with the old revision.
- [ ] Run applicable checks. List commands, results, omissions and reasons.
- [ ] Rehearse rollback or explain how forward repair protects committed work.
- Decision — <accept, retain current layout or pause> with <evidence link>
```

### Working file layout

For an existing module, use the smallest shape that owns the decision. In a consolidated runtime the following paths are relative to the repository root. Bracketed files are conditional.

```text
api/src/Modules/<Module>/
  README.md
  Wallow.<Module>/
    <Resource>Controller.cs                 shared route, authorization and constructor
    Features/<Operation>/
      <Resource>Controller.<Operation>.cs   one action, original method name
      [<Operation>Request.cs]              operation-only HTTP input
      [<Operation>Query.cs or <Operation>Command.cs]
      [<Operation>Validator.cs]
      [<Operation>Handler.cs]
      [<Fact>Mapper.cs]                    local fact to public record
    Models/                                types reused by sibling operations
    Domain/                                rules, identifiers, local facts
    Persistence/                           context, mappings, private queries
    Migrations/                            preserve snapshot and history
    Registration/                          DI, tenant context, routes for messages
    [Messaging/] [EventHandlers/] [Jobs/]   shared write boundary, inbound effects, scheduled work
  [Wallow.<Module>.Contracts/Events/<Fact>Event.cs]
api/tests/Modules/<Module>/Wallow.<Module>.Tests/Features/<Operation>/
api/tests/Wallow.Api.Tests/Integration/<Module>/
api/tests/Wallow.Architecture.Tests/Modules/
```

Keep current CLR namespaces during a move. A partial class shares a namespace and assembly with its root, even when the source sits in a feature folder. Retain the route, XML contract, version and action name. The operation ID is derived from the controller and method. Do not put EF types, internal commands, handlers or private entities in cross-module contracts.

| Choose this when | Files and behavior | Minimum proof |
| --- | --- | --- |
| Read | Follow `Inquiries/…/Features/GetInquiries`. Parse at the action, filter and project at the owner, use untracked reads. Check visibility before projection. | SQL ordering, filtering, empty results, denied tenant and hidden fields |
| Invariant-protected write | Follow `UpdateInquiryStatus` after A3. Validate the input, load tracked state, invoke the aggregate once, persist the change and mapped fact. | Invalid transition, conflicting writers, rollback, exactly the intended committed facts |
| Direct service | Follow the keyed settings reads. Preserve the owning service and keep transport mapping in the action. | Correct service key, permission, fallback, cache invalidation and provider failure |
| Integration subscriber | Place under the receiving runtime’s `EventHandlers`. One independent effect per route. Avoid calling another handler from a handler. | Tenant validation, disabled module, retry, duplicate, out-of-order and dead-letter recovery |
| Protocol or signed endpoint | Keep the adapter and its protocol library. Preserve path base, signing input, challenge and error formats. | Exercise the actual wire exchange with both old and new clients |
| UI or package | Keep route bindings thin. Put the business interaction in the owning app feature. Consume public package exports. | Request isolation, stale cache, browser behavior and packed external consumer |

### Worked example · ScopesList

**Starting point.** `GET /v1/identity/scopes` maps to `ScopesController.List`. The action and `GetApiScopesHandler` each call `IApiScopeRepository.GetAllAsync` and repeat the same seven-field DTO mapping. The repository ignores blank category values and orders by category then code. This global catalog includes platform-only metadata. Visibility does not grant permission to assign the scope.

**Proposed first PR.** Within `api/src/Modules/Identity/`, keep the shared route and constructor in `Wallow.Identity.Api/Controllers/ScopesController.cs`. Make both class declarations partial. Move only the action to `Wallow.Identity.Api/Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs`. Preserve `Wallow.Identity.Api.Controllers` and the original action signature. Replace the repository constructor dependency with `IMessageBus` and use the existing Application handler once. The proposed body of `List` follows the mapping in `Shared.Api/Extensions/ResultExtensions.cs`

```csharp
Result<IReadOnlyList<ApiScopeDto>> result =
    await messageBus.InvokeAsync<Result<IReadOnlyList<ApiScopeDto>>>(
        new GetApiScopesQuery(category), ct);

if (result.IsFailure)
{
    return new ProblemResult(result.Error.Kind.ToHttpStatusCode(),
        result.Error.Code, result.Error.Message, result.Error.RetryAfter);
}

return Ok(result.Value);
```

Return the same successful `Ok` body. Preserve the existing typed action result and map any failure through the project’s problem response helper. Verify handler discovery first. Keep `Wallow.Identity.Application/Queries/GetApiScopes/` and `Wallow.Identity.Infrastructure/Repositories/ApiScopeRepository.cs` in place for the trial. A public query already exists. Avoid inventing another service or event. Compare the extra dispatch cost with the current direct read. If the query has no consumers and the direct path wins, choose a single direct implementation after confirming no indirect dispatch relies on that query.

**Acceptance.** Adapt `Wallow.Identity.Tests/Api/Controllers/ScopesControllerTests.cs`, keep `Application/Queries/GetApiScopesQueryTests.cs`, and exercise `Wallow.Identity.IntegrationTests/Scopes/ApiScopesTests.cs`. Map or mirror the tests under `Features/Scopes/GetApiScopes`. Assert 401, 403 without `ScopeRead`, success, omitted/blank/category/unknown category, order and platform metadata. Verify `ScopesList`, `scopesList`, `scopesListOptions` and `scopesListQueryKey` stay unchanged. Exercise the Web consumer in `apps/wallow-web/src/features/organizations/api.ts` and `components/RegisterClient.tsx`. A second database query, migration, new grant or SDK diff fails this PR. Restore the old constructor and direct action together if the trial fails.

**Next PR.** Choose one adjacent read. Only after that proof, trial a write with a real invariant such as membership approval. Pin role and last-owner rules, transition audit, notification and session effects before moving it. Keep a protocol handler in its existing location until I11.

### Worked example · From an inquiry comment to three reactions

1. `Features/AddInquiryComment` owns HTTP input, validation, the command, handler and conversion from the local fact. Keep business rules with the aggregate. The public record belongs to `Wallow.Inquiries.Contracts/Events/InquiryCommentAddedEvent.cs` and retains `Wallow.Shared.Contracts.Inquiries.Events` for v1.
2. The current `Messaging/InquiryEventWriter.cs` path uses an explicit transaction with an enrolled EF outbox. The handler opts out of the automatic transaction. Preserve the original event ID and occurrence time, include the producer tenant in `X-Tenant-Id`, verify the matching fact, commit, then flush. This helper assumes one pending fact. Revisit the mapping before using it for an operation that raises several. Keep a single transaction owner.
3. In Notifications, inspect `Registration/InquiryDeliveryExtensions.cs`. Route the same fact independently to `InquiryCommentAddedSseHandler`, `InquiryCommentAddedNotificationHandler` and `InquiryCommentAddedInAppHandler`. Do not duplicate a channel effect in the producer. Test mismatched tenant, absent user, muted email, internal content, stale permissions, crash after commit and replay. Resolve P1–P3 before copying recipient logic.
4. For a new event, specify who needs it, the minimal identifiers and fields, nullability, schema version, security classification, intended audience and consumer behavior when disabled. Test old fixtures in both directions. Preserve the current contract when feasible. Do not serialize an entity or copy private text into another stream without a consumer requirement.

### Architecture checks to extend

Use `api/tests/Wallow.Architecture.Tests/` as the entry point. Existing tests provide the starting points below. The proposed assertions require implementation.

| Starting point | Proposed positive assertion | Negative fixture that must fail |
| --- | --- | --- |
| `Modules/ModuleLayoutCoverageTests`, `ModuleIsolationTests` | Every runtime and contracts project has one owner. Cross-module references point only at approved contracts. | A sibling runtime project reference or orphaned contracts assembly |
| `CleanArchitectureTests`, `Modules/InquiryBoundaryTests` | Check namespace dependencies inside consolidated runtimes and retain approved Identity exceptions. | A domain rule using EF, MVC or a provider |
| `Modules/FeatureStructureTests`, `HandlerIsolationTests` | Each migrated action maps to one feature and a test. A dispatched request has one handler. A direct service action may have none. | Duplicate or missing handler, nested handler dispatch, stale exception |
| `ApiConventionTests`, `DenyByDefaultAuthorizationTests` | Match live action metadata to the SDK plus reviewed hidden surfaces, including both userinfo verbs. | A missing authorization rule, changed route, accidental public development action |
| `Modules/ModuleSchemaTests`, `MultiTenancyArchitectureTests` | Module, context, migration history and filters agree. Verify tenant behavior on PostgreSQL as well. | An entity missing its required filter or history pointing at the wrong schema |
| `WolverineConventionTests`, `SharedContractsTests` | Discover the independent public contract catalog and enabled consumers, including instance handlers. | Missing assembly, wrong event attribution or a disabled active handler |
| `Modules/ModuleToggleTests`, `ModuleRegistrationTests` | Test enabled and disabled combinations, handler compilation, API parts and the full migration list. | A route survives module disablement or a required context disappears |

A fresh module also needs a solution entry, tests, `IWallowModule`, the registry and API controller map, optional feature flag, validator registration, persistence and factory where applicable, a contract marker when exported, and a short README with entry points. Follow the [module guide](../../architecture/module-creation.md) and the additional G2 discovery check. Identity API keys do not qualify as a new module.

### Agent handoff

```text
Work only on <ID> at <base SHA>. Resolve <route, operation ID or event> using
scripts/wallow-navigate.py. Read the scoped instructions and the owning test.
Compare one sibling of the same shape. State who owns the decision and list
the exact contract and files that must stay stable. Add a failing behavioral
test first where behavior is missing. Keep a layout-only PR behavior-neutral.
Preserve other work. Run the affected checks below. Return the four paths,
before/after evidence, skipped checks, residual risks and rollback step.
Stop wider conversion if the baseline or ownership assumption proves false.
```

## Verification by change type

Run from the repository root in a clean checkout with the pinned toolchains. These are commands for future work. Run the affected checks on each change, then the release set at the accepted SHA. Use disposable PostgreSQL, Redis-compatible storage, provider fakes and Docker for integration or E2E work.

```sh
# Resolve a use case and a public event
python3 scripts/wallow-navigate.py http ScopesList
python3 scripts/wallow-navigate.py message InquiryCommentAddedEvent
python3 scripts/wallow-navigate.py check
python3 scripts/ci/test_wallow_navigate.py

# Build, architecture, selected module and handler compilation
dotnet restore api/Wallow.slnx
dotnet build api/Wallow.slnx --no-restore
./scripts/run-tests.sh arch
./scripts/run-tests.sh inquiries
./scripts/run-tests.sh inquiries integration
./scripts/run-tests.sh api integration

# Identity has a separate integration project
./scripts/run-tests.sh identity
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration

# Release set, workspace, published consumers and browser journeys
./scripts/run-tests.sh all
pnpm install --frozen-lockfile
pnpm check
./scripts/fork-smoke.sh
./scripts/e2e.sh
python3 scripts/ci/docs_check.py
```

For other module work replace `inquiries` with `branding`, `storage` or `notifications`. For a specific host, pass its test project path to the runner. Use `api/tests/Wallow.Tests.Common` for fixtures and `api/tests/Benchmarks` for repeatable workloads. The SDK check covers published operations. Compare hidden routes against MVC and use live tests for the host, gateway, auth proxy and OpenIddict. Never assume a text search proves runtime dispatch or a complete external caller list.

### Original pilot tasks carried forward

The [pilot](1817-modular-vertical-slices.md) had 33 unchecked items at this revision. Each has one primary destination below. Repeat checks after a rebase. P2 and P4 also require revisiting the evidence for the already checked items 7.3.3 and 4.5.2.

| Original items | Destination | Required evidence |
| --- | --- | --- |
| 1.1.4, 3.4.1, 5.4.1, 5.4.3 | A5 | Controlled navigation and runtime comparison, decision |
| 1.2.2, 2.2.4 | G1 | HTTP baseline and failing guard fixtures |
| 1.2.4, 8.2.1, 8.2.2, 8.2.3, 8.2.4 | I7 | Real keys in the auth pipeline, upgrade, cache and revocation |
| 1.3.3, 5.1.1, 5.1.2 | C1 | Historical contract fixtures and two-way replay |
| 1.4.3 | A3 | SQL and simultaneous writers |
| 4.2.2 | A1 | Staff, submitter and internal-content audience matrix |
| 4.3.3 | A2 | Provider failure, duplicate window and redrive |
| 4.3.4, 5.4.2 | A5 | Mixed producer and consumer compatibility, restore |
| 6.1.1 | B2 | Branding, settings, fallback and denied paths |
| 6.2.4 | D2 | Second contributor exercise |
| 7.3.1, 7.4.3 | B1 | Channel, preference, push, jobs, backlog and recovery |
| 8.1.1, 8.1.2, 8.1.3 | I0 | OIDC, account, organization and seed baseline |
| 8.3.1 | I1–I2 | Scope, role, user and setup operations |
| 8.3.2 | I3–I6 | Organization, client and observability operations |
| 8.3.3 | I8–I11 | Recovery, sign-in, MFA, session and protocol flows |
| 8.3.4 | I12 | Project and domain boundary decision |
| 8.4.1 | D1 | Release and rollback run |
| 8.4.3, 8.4.4 | D2 | Living guidance and accepted revisions |

### Evidence to keep with each release

Record revision, owner, flags, consumer versions, database history, route and contract differences, tenant results, latency and queue measurements, old-reader results and precise rollback action. State what was omitted. Preserve only synthetic or redacted examples. A contributor should be able to tell whether a change is safe to undo after data has been written.

## Review of Wallow #443

**Recommendation — hold rollout.** Keep the feature layout. Resolve tenant targeting and email preferences before enabling inquiry delivery. Settle internal visibility and demonstrate concurrent status behavior before promoting the write example. A file move alone cannot resolve these issues.

Reviewed [#443](https://github.com/bc-solutions-coder/wallow/pull/443) at `ddb4f94b` against `7fb4410d` (621 changed files, 21 commits). References are pinned to that revision. This source review includes two isolated reproductions on the compiled revision. No production system or real customer data was used. The two delivery paths existed before #443. The new publisher makes them reachable from committed inquiry writes. The Identity rollout is separate.

**Local reproduction.** A synthetic public staff reply went through the compiled inquiry handlers. The check used the actual Redis dispatcher, subscriber, serializer and connection manager with in-memory Redis callbacks. The actual email validator and delivery service used a fake provider, template, repository and a preference checker configured to deny email. The controls used the existing tenant channel and delivery metadata independently of the handlers. The check failed both delivery expectations as intended for a regression test on this revision.

| Path | Observed with current handlers | Control on the same build |
| --- | --- | --- |
| SSE intended for user U in tenant A | A/U and B/U received a comment. A/V received none. | Publishing on tenant A with TargetUserId U reached A/U alone. |
| Linked user with email denied | 0 preference checks, 1 fake send | Supplying the user ID and type produced 1 check and 0 sends. |

These results establish the downstream routing and preference gaps. They do not exercise live Redis, HTTP authentication, PostgreSQL or a real mail service. Add permanent regression cases under `Wallow.Api.Tests/Services` and `Wallow.Notifications.Tests/EventHandlers`, then run the integrated scenarios in A1 and A2.

### Standards

**S1 · Documented rule · Test navigation.** [api/AGENTS.md L20–24](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/AGENTS.md#L20-L24) says “Mirror the operation in the test project.” Only 31 of 49 migrated action folders have a matching test folder with C# sources. Inquiries has 7/7, Notifications 14/19, Storage 10/20 and Branding 0/3. For example, [UpsertBranding](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Branding/Wallow.Branding/Features/UpsertBranding/OrganizationClientBrandingController.UpsertBranding.cs#L37) has a [denial test in a shared controller suite](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/tests/Modules/Branding/Wallow.Branding.Tests/Api/OrganizationClientBrandingControllerTests.cs#L168). [FeatureStructureTests](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/tests/Wallow.Architecture.Tests/Modules/FeatureStructureTests.cs#L69-L87) checks the action sources. Mirror focused tests or explicitly map shared suites and enforce the mapping. The folder count measures discoverability, not test coverage.

**S2 · Design judgment · Contract discovery.** [AsyncAPI](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Wallow.Api/Extensions/AsyncApiEndpointExtensions.cs#L23-L25) appends `typeof(InquirySubmittedEvent).Assembly`. [WolverineConventionTests](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/tests/Wallow.Architecture.Tests/WolverineConventionTests.cs#L106-L108) repeats the list. Following the [module guide](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/architecture/module-creation.md#L86-L96) alone leaves a future contracts assembly invisible to both lists. Give public contracts one catalog separate from enabled handler assemblies. Independently check the catalog against projects on disk. Test source attribution with the producer disabled.

**S3 · Design judgment · Inherited risk of losing a logo.** [UpsertBranding L107, 128, 135, 167](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Branding/Wallow.Branding/Features/UpsertBranding/OrganizationClientBrandingController.UpsertBranding.cs#L107-L167) deletes the previous object before uploading and committing the replacement. [DeleteLogo L43–46](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Branding/Wallow.Branding/Features/DeleteLogo/OrganizationClientBrandingController.DeleteLogo.cs#L43-L46) deletes before commit too. A failed upload or transaction can leave a row pointing at a missing object. This predates #443. Defer removal until commit, test failures and withhold these methods as examples of safe storage writes.

**S4 · Design judgment · Durable recovery.** The [messaging guide L152–153](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/architecture/messaging.md#L152-L153) says a second instance “does not see events published by the first.” The [pilot record L43](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L43) reports a second process recovering three envelopes. Explain the difference between live broadcast to every instance and recovery of pending durable work by a replacement process.

### Spec

The acceptance criteria come from the [original migration plan](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md).

**P1 · High · A comment can reach the same user in another tenant session.** [L324](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L324) requires “All three facts reach only their intended recipients.” The [handler](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquiryCommentAddedSseHandler.cs#L15-L40) checks the producer tenant, then sends the full staff reply by user ID. The [Redis subscriber](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Wallow.Api/Services/SseRedisSubscriber.cs#L98-L102) and [connection manager](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Wallow.Api/Services/SseConnectionManager.cs#L108-L144) select subscribed sessions for the user without checking tenant. This concerns one principal connected in two tenants. Publish to the tenant with the target user set. Test the intended session, the same principal in a second tenant, and another principal in the first tenant.

**P2 · High · A linked submitter’s email mute can be bypassed.** [L440](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L440) requires “Test disabled channels, muted preferences, public and internal comments.” [InquiryCommentAddedNotificationHandler](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquiryCommentAddedNotificationHandler.cs#L28-L34) omits both user ID and notification type. [EmailDeliveryService](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Notifications/Wallow.Notifications/Channels/Email/Delivery/EmailDeliveryService.cs#L26-L35) checks preferences only when both exist. Pass the linked user and canonical inquiry-comment preference key. Verify zero provider calls for a muted linked submitter through the actual handler and separately define guest behavior.

**P3 · Decision required · Internal recipients.** [L69](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L69) says “Use a separate design decision for pagination, new events or changed permissions.” The [SSE handler](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquiryCommentAddedSseHandler.cs#L24-L36) moved from `inquiries.manage` to `InquiriesRead` for staff, including internal comments. [L41](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L41) acknowledges it. The [HTTP read](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Inquiries/Wallow.Inquiries/Features/GetInquiryComments/InquiriesController.GetInquiryComments.cs#L20-L32) already permits staff readers to see internal comments. Decide what happens when a reader is also the submitter. Pin the chosen policy on both transports before closing [L287](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L287).

**P4 · Missing acceptance evidence · Two writers.** [L320](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/docs/plans/2026-12-30/1817-modular-vertical-slices.md#L320) marks “Test simultaneous writers” complete. The [handler](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus/UpdateInquiryStatusHandler.cs#L26-L34) reads before the [outbox transaction](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Inquiries/Wallow.Inquiries/Messaging/InquiryEventWriter.cs#L33-L39). The [status mapping](https://github.com/bc-solutions-coder/wallow/blob/ddb4f94b400e1c1e74a8c70ad51edca53d164805/api/src/Modules/Inquiries/Wallow.Inquiries/Persistence/Configurations/InquiryConfiguration.cs#L71-L75) specifies no concurrency token. Two stale writers could produce separate facts for one transition. No synchronized two-context test was found. Reproduce against PostgreSQL and agree on stale-write behavior in a separate decision. Event-ID deduplication cannot combine two independently created IDs.

**Standards — 4 findings, most consequential is S3, loss of the previous logo. Spec — 4 findings, most consequential is P1, cross-tenant session delivery.**
