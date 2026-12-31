**status: completed**

# Wallow architecture transition

**Completed all six phases, 27 steps and 58 tasks.** The [runtime at `0c64879a`](https://github.com/bc-solutions-coder/wallow/commit/0c64879ab09dd9c9d93ee3778bbbffce6a95e0b0) passed acceptance with test corrections through `77d1672e`. Each business module has one runtime. Identity owns API keys and OpenIddict still handles the protocol. The current tenant pipeline remains in place. Finbuckle is a separate evaluation.

See the [final checks and rollback](#acceptance-at-0c64879a), [tenant handoff](#tenant-handoff) and [review order](#review-order). The [starting PR](https://github.com/bc-solutions-coder/wallow/pull/443) at `ddb4f94b` supplied the comparison data. The [pilot](1817-modular-vertical-slices.md) and [repository review](2054-repository-migration-path.md) retain their original scope. Their historical checklists are independent of this one.

## What counts as done

- Five business modules have a predictable operation and test location. Each has one runtime. Inquiries also has a contracts project. Identity owns key management and authentication. Identity operations moved before the four original projects were consolidated.
- Every ordinary HTTP operation has one owner and a discoverable behavioral test. Every dispatched request has one handler. A direct service call needs no forwarding handler. Protocol and development endpoints have explicit tests.
- Both delivery regressions are closed. Concurrent writes, logo failure, replay, isolation and permission behavior have evidence. No unapproved changes to externally observable contracts, data, job identities or clients remain.
- A clean checkout can build, upgrade, exercise the supported journeys and return to a compatible revision. Document the next Finbuckle experiment separately. Completing that experiment is outside this goal.

**Scope limit.** No new broker, service, tenant package, custom tenant abstraction or data-model redesign. Keep apps, packages, shared infrastructure and deployment scripts in place. Modify them only for a demonstrated dependency, broken check or compatibility issue. Defer broad package reviews, stylistic renaming and performance studies. Check for unexpected query or latency regressions on changed paths.

## How to repeat the migration checks

Use one business change per PR. Larger steps list groups, not one large commit. First capture a passing characterization test for a move or a failing regression for a bug. Change the smallest owner, update its test and callers together, and compare the contract before marking the task done. A bug fix must be independently releasable from a structural move.

The Markdown checklist is the durable record. At each exit, record the candidate SHA, commands, results, approved behavior changes, rollback point and next unchecked ID. A failed or skipped required check leaves the step open. When the base changes, repeat affected checks. Do not merge two acceptance decisions into a single checkbox.

## Phase map

6 phases · 27 steps · 58 tasks. All exits passed. The dated checkpoints below preserve the order of the changes and the evidence available at each step.

| Phase | Steps | Tasks | Finish when |
| --- | --- | ---: | --- |
| 1. Baseline | R1, R2, I0 | 7 | The route, tenant, message and database baselines are reproducible. Every known failure has a named test and owner. |
| 2. Functionality | A1, A2, A3, A4 | 9 | A linked user receives only the appropriate delivery, conflicting writers have a tested outcome, and a failed logo change preserves the current object. |
| 3. Architecture tests | G1, C1, B1, B2 | 9 | All 49 migrated actions are covered by a feature test or a verified shared test. Illegal dependencies fail the guard suite. The API starts with supported module combinations and old events still dispatch. |
| 4. Identity features | I1, I2, I3, I4, I5, I6, I7, I8, I9, I10, I11 | 22 | All 109 published Identity operations and the 8 extra verb/path pairs have passing behavioral tests and assigned source locations. Old clients, permissions, OAuth grants, key use and revocation still work. |
| 5. Assembly switch | M1, M2, M3 | 7 | A clean checkout loads one Identity runtime with one set of controllers, handlers and validators. Schema, histories, contract names, jobs, active sessions and the previous client survive a rehearsal. |
| 6. Acceptance | V1, V2 | 4 | The full required test matrix passes on a recorded revision. No unresolved isolation, data-loss or compatibility failure remains. The final check and rollback record are reproducible. |

## Phase 1 · Freeze behavior and tenant ownership

Record what works and reproduce what fails on the actual starting revision. No runtime changes.

### R1 · Pin the starting revision

API and QA · Start here · start

- [x] **R1.1** Record the accepted SHA of #443 or its successor, module flags, test data and previous compatible build. Reuse the CI run only for matching code. Check the registry, API controller map and two Identity handler assemblies.
- [x] **R1.2** Capture MVC verbs, routes, policies, errors, SDK symbols, event type names and enabled handlers. The reviewed snapshot has 156 SDK operations and 10 extra verb/path pairs. Compare with live MVC metadata and keep OpenIddict, health, realtime and gateway probes separate.
- [x] **R1.3** Take a disposable populated database snapshot. Save the EF migration IDs, pending durable messages, delayed jobs, client and key fixtures with synthetic data. Repeat a read, a write and a login with the previous client.

### R2 · Freeze tenant behavior at public boundaries

Identity and shared infrastructure · After R1 · tenant matrix

- [x] **R2.1** Turn the tenant matrix below into parameterized tests. Reuse existing kernel, middleware, Identity, messaging and integration suites. Verify a request, job or message for tenant B cannot inherit tenant A after success, cancellation or failure.
- [x] **R2.2** Include an actual authenticated API request and two simultaneous sessions for one user. Preserve existing authorization and override rules. Classify unexpected exposure as a defect. Never record it as the new expected behavior.

### I0 · Record Identity contracts and operational dependencies

Identity owner · After R1 · 39 event records

- [x] **I0.1** Capture the grant, consent, refresh, logout, key authentication and session revocation journeys. Save permission metadata, claim names, error codes, redirect behavior, issuer, cookie scope and seeded IDs. Include the separate Identity integration project.
- [x] **I0.2** Trace current Identity messages to audit, email, branding, session and telemetry consumers. Save representative serialized jobs for session, OpenIddict-token and invitation pruning. Record existing code-generation, schema and error-catalog discovery.

**Exit** — The route, tenant, message and database baselines are reproducible. Every known failure has a named test and owner.

**Rollback** — Keep the current build. If the baseline changed, refresh the evidence and avoid replaying fixes already merged.

## Phase 2 · Fix confirmed defects and settle risky behavior

Close the specific failure cases before reusing the examples in other modules. Each change gets its own behavioral test.

### A1 · Limit inquiry replies to the correct session

Notifications and API · After R2, I0 · review P1 and P3

- [x] **A1.1** Reproduce a public staff reply to U in tenant A. Open A/U, B/U and A/V sessions. Cover the real comment handler, Redis subscriber and connection manager. Assert only A/U receives the payload, including after reconnect. Test an unsubscribed session and mismatched producer tenant.
- [x] **A1.2** Use the tenant channel plus the existing target-user filter for linked submitters. Check the published envelope and the delivered payload. Exercise real Redis with disposable data. Keep intentionally global events unchanged.
- [x] **A1.3** Record the internal-comment audience for read-only staff, submitters and a staff member who is also the submitter. Compare HTTP, SSE, in-app and email paths. Require an explicit policy decision before widening access.

### A2 · Honor notification preferences

Notifications · After R2, I0 · review P2

- [x] **A2.1** Exercise a linked submitter through the actual comment handler, preference store and a fake mail provider. Test global mute, type mute, another tenant’s preference, enabled mail, disabled module and internal content.
- [x] **A2.2** Pass the linked user ID and the same notification type key that settings persist. Muted cases must produce zero provider calls and no pending email. The allowed case produces one send in a normal attempt. Test guests separately. Never infer an account from its email address.

### A3 · Prove transition consistency under contention

Inquiries · After R2, I0 · review P4

- [x] **A3.1** Synchronize two PostgreSQL contexts after reading the same inquiry. Attempt identical and conflicting status changes. Record resulting state, response codes, distinct event IDs and delivery counts per handler. Repeat after a transient failure.
- [x] **A3.2** If both writers can publish the same logical transition, agree on stale-write semantics and fix that outcome separately. Test that an unsuccessful write leaves no new fact. Do not silently change HTTP errors or add a schema change in a folder move.

### A4 · Protect logos across failed storage writes

Branding and Storage · After R2, I0 · review S3

- [x] **A4.1** Fail upload, database commit, duplicate insert and deletion independently. After each failure, verify the committed row still points at a readable object. Include a registration race and an uncertain transaction outcome.
- [x] **A4.2** Stage the new object, commit the reference and event, then invalidate the cache and clean up superseded keys safely. For deletion, commit removal of the reference first. Test retry and orphan cleanup without deleting another writer’s winning key.

**Exit** — A linked user receives only the appropriate delivery, conflicting writers have a tested outcome, and a failed logo change preserves the current object.

**Rollback** — Keep verified safety fixes when reverting a later refactor. If safe delivery cannot be proven, pause the affected delivery path and preserve queued work.

## Phase 3 · Enforce the feature layout and close the pilot

Verify four already-migrated modules in place. Extend the existing architecture suite before changing the remaining module.

### G1 · Make operation ownership and tests enforceable

Architecture · After A1, A2, A3, A4 · review S1

- [x] **G1.1** Extend `FeatureStructureTests` and `ModuleLayoutCoverageTests`. Require one partial action per ordinary operation and one handler per dispatched request. Admit direct service actions. Keep shared authorization on the controller. Verify static and instance handlers.
- [x] **G1.2** Resolve the 18 missing test-folder matches. Branding has 3, Storage 10 and Notifications 5. Move focused tests with their behavior or map a specific shared suite and method. A matching directory alone cannot prove the assertions.
- [x] **G1.3** Add negative fixtures for a sibling runtime dependency, domain access to EF or MVC, duplicate handlers, nested dispatch, missing test and missing authorization. Keep the narrow ASP.NET Identity domain exception. Verify the checks fail for the right reason.

### C1 · Preserve cross-module contracts and event discovery

API and contracts · After G1 · review S2 and S4

- [x] **C1.1** Check all 47 contract event declarations against active producers and consumers. Use a common list of public contract assemblies for AsyncAPI and convention tests. Compare with projects on disk separately. Keep enabled handler discovery independent. Do not activate dormant contracts.
- [x] **C1.2** Verify `ClientBrandingUpdatedEvent` reaches the static audit and instance display-name handlers. Check message source attribution, disabled consumers, saga steps and no duplicate handlers. Reconcile documentation for durable takeover versus live broadcast. Replay a stored v1 envelope.

### B1 · Verify Inquiries and Notifications together

Inquiries and Notifications · After C1 · 26 routes

- [x] **B1.1** Exercise all 7 inquiry and 19 notification operations. Cover empty and unauthorized comment lists, public submission, status changes, unread counts, preference changes, device registration, key rotation and delivery failures. Compare DTOs, list ordering, SQL calls and activity tags.
- [x] **B1.2** Prove state and delivery intent commit together. Check submission, status and comment fan-out of 3, 2 and 3 independent handlers. Simulate crash before flush, restart, redrive and duplicate input. Verify persistent in-app deduplication and record the external send retry window.

### B2 · Verify Branding and Storage together

Branding and Storage · After C1 · 23 routes

- [x] **B2.1** Exercise the 3 client-branding actions and all 20 Storage verb/path pairs. Include signed GET and PUT excluded from the SDK, upload completion, scanner rejection, tenant limits, file ownership, provider failures and invalid signature or expiry. Cover Identity’s separate organization branding fallback.
- [x] **B2.2** Run local and S3-compatible storage checks across restart. Reissue process-key local links. Verify the legacy retry-email and orphan-sweep job aliases, the shared upload command and settings precedence. Check optional modules disabled and enabled.

**Exit** — All 49 migrated actions are covered by a feature test or a verified shared test. Illegal dependencies fail the guard suite. The API starts with supported module combinations and old events still dispatch.

**Rollback** — Revert an incorrect discovery change with its fixture. Retain working boundaries and the phase 2 fixes. Never disable a failing guard globally.

## Phase 4 · Move Identity by capability inside the current projects

Keep Identity core and its four assemblies intact. Pilot one read. Move the remaining ordinary operations in small batches with their tests. Keep API keys inside Identity.

### I1 · Pilot ScopesList, then move adjacent reads

Identity owner · After B1, B2 · 7 SDK

- [x] **I1.1** Start with `GET /v1/identity/scopes` alone. Preserve `ScopesController.List`, `ScopeRead`, optional category, ordering, platform-only metadata and `ScopesList`. Move the action and test first. In a separate cleanup use one mapping for the action and `GetApiScopesHandler`. Verify zero extra database queries and unchanged generated functions.
- [x] **I1.2** Prove the new location is discoverable from the SDK and the Web registration form. Then move Roles.GetRoles, Roles.GetRolePermissions, Users.GetUsers, Users.GetUserById, Users.GetCurrentUser and Me.GetOrganizations. Test 401, 403, owner, administrator, wrong tenant and empty results as applicable.

### I2 · Bootstrap, user changes and development support

Identity owner · After I1 · 7 SDK plus 1 development

- [x] **I2.1** Migrate Setup.GetStatus and CreateAdmin together with their existing requests. Test simultaneous first setup, seeded state and reruns. Preserve the authorized development-only isolated-org endpoint, 404 outside Development and exclusion from OpenAPI.
- [x] **I2.2** Move create, activate, deactivate, assign-role and remove-role separately. Verify privilege boundaries, lockout, last-administrator protection, audit facts, access revocation and session eviction.

### I3 · Organization lifecycle and settings

Identity owner · After I2 · 21 SDK

- [x] **I3.1** Group the 14 non-membership Organizations actions into directory and lifecycle, platform suspension, organization branding, enrollment and settings. Preserve ownership, fallback, audit and approval rules. Test the effect of each state transition.
- [x] **I3.2** Move the seven IdentitySettings operations. Compare user override, tenant override, default, delete and invalidation behavior with the old version. Verify separate keyed services for Storage and Identity.

### I4 · Membership decisions and invitations

Identity owner · After I3 · 17 SDK

- [x] **I4.1** Move the 12 membership operations around member lists, approval, denial and clearing, suspension, reinstatement, leaving and removal. Preserve the transition owner and protect the last owner during competing requests. Check session invalidation and audit.
- [x] **I4.2** Move the five invitation operations. Test issuance, expiration, wrong organization, duplicate acceptance, revoke, pruning and mail. Verify only one membership is created after retries.

### I5 · Platform and organization clients

Identity owner · After I4 · 16 SDK

- [x] **I5.1** Keep six platform Clients operations distinct from ten organization client operations. Test client registration, secret rotation, scope limits, redirect rules, suspension and reinstatement with the correct actor.
- [x] **I5.2** Exercise failed registration, deletion, revocation and out-of-order branding events. Verify secrets appear only where intended. Test the consumer-facing directory and current display name after retries.

### I6 · Client observability

Identity owner · After I5 · 4 SDK

- [x] **I6.1** Keep enable, rotate, revoke and disable under OrganizationClients. Preserve the desired-state event and provisioning consumer.
- [x] **I6.2** Test replay, delayed delivery, gateway outage and client deletion against the existing gateway contract. Confirm stale registrations cannot recover access and the latest approved state converges.

### I7 · API key lifecycle and request authentication

Identity owner · After I1 · 3 SDK

- [x] **I7.1** Keep `CreateApiKey`, `ListApiKeys` and `RevokeApiKey` under Identity. Preserve `ApiKeyManage`, owner checks, limits, one-time secrets and the existing `/v1/identity/auth/keys` routes. No second module, registry entry, migration or key store.
- [x] **I7.2** Through the real middleware, exercise blank, expired, revoked, valid, insufficient-scope and mixed credentials. Include an Inquiries call, cache outage and repeated revocation. Test existing synthetic keys after restart and rollback. Never log the key.

### I8 · Registration and recovery

Identity and Auth · After I2 · 10 SDK

- [x] **I8.1** Move register, verify email, forgot and reset password, change and confirm email. Preserve account privacy, expiry, rate limits, tenant binding, mail links and error shapes.
- [x] **I8.2** Move the send and verify pairs for magic links and OTPs. Check retries, attempt limits, single use, replay, delayed delivery and absence of a session after failure.

### I9 · Login and external providers

Identity and Auth · After I8 · 10 SDK

- [x] **I9.1** Move Login, VerifyMfaChallenge, SignOut, GetClientTenant and ValidateRedirectUri. Exercise successful login, lockout, interrupted MFA, unsafe return targets and session teardown.
- [x] **I9.2** Move the five external-provider and ticket operations. Test correlation state, all upstream cookies, repeated tickets and the real Auth base path.

### I10 · MFA, sessions and consent

Identity and Web · After I9 · 13 SDK

- [x] **I10.1** Migrate the nine MFA actions. Cover enrollment, grace periods, challenge, recovery codes, administrator resets, token exchange, lockout and replay. Keep the domain decisions with their existing owner.
- [x] **I10.2** Move both Session and both MeAuthorizations operations. Verify consent withdrawal, server-side session and token invalidation, logout notification, live stream closure and isolation of unrelated sessions.

### I11 · Check OIDC and hidden adapters last

Identity and relying parties · After I6, I7, I10 · 1 SDK plus 7 OIDC

- [x] **I11.1** Move `AuthorizeContext.Get`. Keep the Authorization, Logout, Token and Userinfo controllers as named protocol adapters. Exercise GET and POST authorize, GET and POST logout, POST token and both userinfo verbs. Preserve OpenIddict path-base, discovery, signing-key and revocation behavior.
- [x] **I11.2** Use real Auth, Web and an external relying party for PKCE, consent denial, redirect mismatch, client credentials, refresh, audience, revoked credentials and front- and back-channel logout. Reconcile the 117 Identity pairs against R1. Ensure every ordinary action is now covered.

**Exit** — All 109 published Identity operations and the 8 extra verb/path pairs have passing behavioral tests and assigned source locations. Old clients, permissions, OAuth grants, key use and revocation still work.

**Rollback** — Revert the last operation with its tests and registrations. Earlier batches stay usable because namespaces, contracts and persistence are stable.

## Phase 5 · Switch Identity to the final runtime

Make this a mechanical change after the features are green. One runtime is the proposed target. Preserve the real domain boundary, protocol semantics and serialized identities.

### M1 · Prove the boundary before combining projects

Identity and architecture · After I11 · preflight

- [x] **M1.1** Check the project graph, namespace rules, friend assemblies, seed access, public contract consumers, migrations, resources and persisted type names. Verify clean-build tests can catch domain-to-infrastructure imports even when assemblies merge. Maintain the narrow ASP.NET Identity exception.
- [x] **M1.2** Prepare the transition for `DenyByDefaultAuthorizationTests` and other source-path checks. Resolve the expected source through the actual registered layout and fail if missing. Use an exact protocol and development exception list. Verify the old layout passes and an invented bypass fails.

### M2 · Change references and registrations as one unit

Identity and API · After M1 · single structural PR

- [x] **M2.1** Combine the four runtime projects under `Wallow.Identity`. Move existing feature trees by prefix. Co-locate operation-only requests, validators, DTOs and handlers while preserving CLR namespaces. Retain shared services, domain rules, EF maps, migrations and OpenIddict adapters. Preserve needed friend access. Avoid duplicate types or a new contracts assembly.
- [x] **M2.2** Update `api/Wallow.slnx`, registry, controller map, API, seeder, tests, benchmark references and build inputs. `IdentityModule` remains core and returns a single handler assembly. Register validators once. Verify both Identity and API-key error catalogs. Remove obsolete project entries in the same change.
- [x] **M2.3** Preserve the identity schema, factory, snapshot and migration IDs, including `AddIdentityApiKeys`. Verify old serialized jobs and type headers. If needed, install compatible aliases before writing new identifiers and keep previous readers during rollback.

### M3 · Prove both directions on disposable infrastructure

Identity and API · After M2 · go or revert

- [x] **M3.1** Build from clean output. Run the architecture suite, both Identity suites and API handler compilation. Compare the registry, actions, policies, contracts, handlers and SDK to R1. Reject duplicate registrations and unapproved schema or wire changes.
- [x] **M3.2** Run migrations and seed twice on empty and populated databases. Replay synthetic sessions, keys, delayed jobs and pending messages. Restart, then run the previous compatible reader against the upgraded state. Require stable IDs, no lost work and no duplicate persistent effects.

**Exit** — A clean checkout loads one Identity runtime with one set of controllers, handlers and validators. Schema, histories, contract names, jobs, active sessions and the previous client survive a rehearsal.

**Rollback** — On a failed rehearsal keep the tested four-project version from phase 4. Restore all references and registrations together. Leave the gate open and record the blocker. A permanent exception needs a separate decision.

## Phase 6 · Verify the whole application and hand off tenancy

Check one final candidate across API, tests and actual consumers. End with a stable revision for a separate Finbuckle evaluation.

### V1 · Run the integrated release checks

Maintainers · After M3 · final SHA

- [x] **V1.1** Run the release checks below. Verify nonzero discovery in expected suites. Repeat hidden-route, external-client and event comparisons with supported flags. Cover real PostgreSQL and Redis, multi-session delivery, login, key authentication, dashboard access, file transfer and comment submission.
- [x] **V1.2** Test old and new readers in supported order. Compare request errors, query counts, pending work, retries, duplicate persistent effects and authorization outcomes. Re-run affected checks after fixes. Record the rollback revision and recovery evidence.

### V2 · Make the pattern repeatable and close the goal

Maintainers · After V1 · finish

- [x] **V2.1** Update scoped instructions, module READMEs, creation and messaging guides, navigation fixtures and CI paths only where behavior changed. From a clean checkout, use a route and matching test to trace one read and one write without reading the full plan.
- [x] **V2.2** Record all six exits and unresolved non-blocking follow-ups. Mark this plan completed only when its evidence is present. Hand off the tenant matrix, SHA, representative requests and failing-test locations to the separate Finbuckle goal. Do not install the library in this migration.

**Exit** — The full required test matrix passes on a recorded revision. No unresolved isolation, data-loss or compatibility failure remains. The final check and rollback record are reproducible.

**Rollback** — Pause affected writes, preserve pending work, restore the last compatible registrations and readers, then reconcile committed state. Prefer forward repair if old code cannot safely read the new state.

## Execution log

### Baseline at ddb4f94b

- **R1.1–2** · PR #443 remains open. The rollback build is `ddb4f94b400e1c1e74a8c70ad51edca53d164805`, tree `2a22a909820aa2b68a4c6d9e3bd0b8c99e6ee6b3`. Its [CI](https://github.com/bc-solutions-coder/wallow/actions/runs/52837016011) applies only to that revision. Identity is core. Enable Branding, Notifications, Storage and Inquiries. The registered Identity handler assemblies are Application and Infrastructure.
- The real MVC descriptor collection yielded 166 distinct method/path pairs. Compare sorted verb, unexpanded MVC template, controller and CLR method, policy, roles, schemes and anonymous metadata. The SDK owns 156. The others are seven connect requests, one isolated-organization development action and two signed local file methods. Keep discovery, gateway, health and event streams outside that count. Use the checked-in v1 spec, TypeScript SDK, query exports and error catalogs from this commit for comparison.
- **R2.1** · The tenant filters passed 30 kernel, 33 infrastructure and 445 Identity cases on the baseline. Three additional job cases cover success, failure and cancellation, including a subsequent unscoped message and a different tenant (36 infrastructure tests). The key test uses production tenant registration because the test host fallback masks the ambient tenant in a new handler scope.
- **I0.2** · The two public contract assemblies contain 47 concrete event types. A scan of declared public static and instance methods matched 36 to at least one Handle, HandleAsync or Start method. This is a candidate list, not proof of delivery. Recheck active handlers, saga continuations and disabled modules at C1. The three pruning jobs serialize with the suffix `, Wallow.Identity.Infrastructure`. Keep that suffix after consolidation. The API compiles handlers dynamically, registers validators explicitly and builds errors from enabled modules. Preserve both Identity catalogs, the identity schema and all 15 migration IDs across six schemas.

- **R1.3** · Replayed the ddb4f94b migration and seed services on disposable PostgreSQL 18 with Valkey 9. The admin login and ticket exchange succeeded. The compatibility fixture schedules each pruning job two days out and stops the writer after the inquiry, its event and its three destinations commit, before the flush. The dump contained three Incoming Wolverine envelopes and three Scheduled Hangfire jobs. Keep the synthetic key, session cookie and backup outside Git. Restore a fresh copy for each comparison.

### Tenant delivery at 9a06b094

- **R2.2, A1.1–3** · The authenticated Valkey run reproduced an overlapping heartbeat wait on the first payload, then a public comment arriving on B/U from A/U. Keep one pending timer and channel read, and select both tenant and user for the comment and the stored preview. The stream regression checks A/U, B/U, A/V, disconnect, unsubscribe and reconnect. A mismatched producer is rejected. Two real key tests passed at 62641567, including a forbidden scope and revocation.
- A reader who is also the submitter retains the same internal HTTP and stream access as other authorized readers. Reader status alone cannot post. An ordinary submitter receives no internal content. No internal email or in-app preview. Nine delivery integration cases passed across A1 and A2, including the negative controls. See `InquiryHttpTests.Realtime.cs` and `InquiryHttpTests.Email.cs` in the API integration project. Keep e8982ac6 as the baseline, but disable affected delivery before any rollback to the known leak. Next verify stored mail preferences.

### Stored email preferences at 0d3a686d

- **A2.1–2** · Both the global and InquiryComment mutes initially called the fake provider once. On PostgreSQL with the linked ID and exact setting key they produced no pending mail and no provider call. Enabled delivery and another tenant's mute each allowed one normal send. Guest handling stays independent of any account with the same address. Disabled Notifications and internal comments send nothing.
- The combined A1 and A2 runs passed 652 Notifications tests and 68 focused API tests, including handler compilation. The old reader also retrieved the committed inquiry and original session, and deserialized all three delayed jobs on restart. No claims, templates, schema or public event shapes changed. Preserve realtime isolation at 797e5ffe and pause mail if reverting this fix. Next verify contention.

### Serialized status writes at 7a4cc21a

- **A3.1–2** · The synchronized ddb4f94b run returned 200 twice, wrote two IDs and delivered twice to each handler for the same Reviewed transition. A simulated PostgreSQL serialization failure produced the same duplicate. Now a tenant-scoped row lock and fresh status comparison add one scalar read per valid transaction attempt. A stale decision uses the existing invalid-transition response (422), a missing row keeps 404. The approved state, outbox and both deliveries remain atomic.
- Reviewed/Reviewed and Reviewed/Contacted, each with and without SQLSTATE 40001, now return 200 and 422, store Reviewed, and publish one event ID once to each destination. The isolated change passed 16 HTTP tests and 177 Inquiries cases. No model or migration changes. Keep the delivery fixes at f82ecdd4 if reverting. Serialize writers before any rollback. Next verify logo replacement.

### Logo replacement at dde97b15

- **A4.1–2** · Eight PostgreSQL scenarios and two lifecycle tests reproduced the problem. The additional lost-acknowledgement test caught a retry overwriting a later writer. The isolated Branding suite passed 107/107 including nine PostgreSQL cases and a model/snapshot check.
- Stage a unique object, serialize reference updates for that client with a transaction advisory lock and commit the reference and event together. No provider I/O occurs under the lock. Verify an uncertain outcome from the primary before deleting. Keep both objects for manual reconciliation if verification fails. Log provider failures after two cleanup attempts. Pause logo writes before a rollback to 1f115fb3. No schema, job or event changes. Next close the audit test timing gap and verify the integrated suites.

### Architecture gates on the corrected 02af958b stack

- **G1.1–3** · 322 architecture cases passed. The feature guard parses partial declarations and public action methods. It checks the 31 existing test locations and 18 explicit controller or integration methods. A shared test must still exist and be an executable Fact or Theory. Missing, skipped and misnamed examples fail. Direct service calls stay legal. The separate handler check includes static and instance consumers and the shared upload request.
- The guards rejected the sibling implementation dependency, EF and MVC domain references, nested Wolverine dispatch, duplicate handlers and missing authorization. Keep the ASP.NET Identity exception limited to the user and role entities and still reject MVC. Formatting and analyzer fixes for the baseline, status change and branding tests are included. Roll back guard code together with its examples, retaining the four fixes. Next verify public catalog discovery.

### Identity baseline and phase 1–2 exits

- **I0.1** · 287 of 288 original Identity integration cases passed. The first audit check expired before the first buffered handler finished compiling. Explicit Wolverine tracking then exposed a missing email in the fixture's nonexistent user. Persisting a synthetic member and waiting for the consumer passed all five affected cases, including a single audit row, actor and tenant. No production timing change. The original baseline remains ddb4f94b.
- The unchanged integration harness exercises PKCE, consent, redirects, refresh reuse, logout and token revocation. Keep `sub`, `org_id`, `scope`, `api_key_id` and `auth_method`, the configured OpenIddict issuer and the root-path HTTP-only Lax application cookie. The test domain is host-only. The compatibility dump retains roles, scopes, client IDs, an active cookie, a key and queued jobs. Never put those credentials in the repository.
- **Phase 1** · 7 tasks covered by the ddb4f94b baseline, tenant tests at 62641567, Valkey reproduction and corrected audit fixture. **Phase 2** · 9 tasks covered by the individual fix results above. The corrected stack at 02af958b includes test-only CI corrections. Retain all four fixes for the remaining migration. The full candidate needs its own integration run. Next finish the event catalog and consumer checks.

### Discovery and behavior at 89501709 and c34b2d0c

- **C1.1–2** · 16 architecture, 82 AsyncAPI and tagging, and 13 API cases passed. A temporary third contracts project failed the independent disk check. With Notifications on and off, the catalog matches the registered Wolverine consumers. Of 47 declarations, 34 have producers and consumers, nine have only a producer, four are declarations only. Reflection alone had overcounted two consumers. Leave the unregistered email-change methods inactive. A stored v1 branding event reached two independent queues, wrote one audit record and applied the current display name. Revert discovery with its fixtures to b8f00967 if needed.
- **B1.1–2** · The 7 Inquiries and 19 Notifications actions have feature or shared test ownership. The focused runs above include permission failures, preference persistence, unread and device flows. Submission, status and comment retain 3/2/3 consumers. Restarting the original writer's database drained three incoming envelopes, ran the delayed jobs, and left zero dead letters. Repeating the same event ID still left one in-app row. A failed local SMTP attempt remains retryable. A provider can deliver twice if it accepts a send before acknowledgement fails. Do not promise exactly-once external delivery. The only added status query is the row-lock check described in A3. Recheck the combined host before the Identity switch.
- **B2.1–2** · 107 Branding and 548 Storage tests passed in their respective runs. All 20 Storage requests have direct controller coverage, including signed GET and PUT. Completion failure, scan rejection, expiry, retry, uploader and tenant rules and settings precedence have explicit assertions. Three job compatibility cases passed. Three fresh processes against local files and a loopback TLS S3-compatible emulator read the prior bytes. Local process-key links required reissue, S3 links survived. The separate Identity branding tests are ready for I3. The final gate compares distinct versions.
- **Phase 3** · 9 tasks covered by G1, C1, B1 and B2. Keep the feature, event and negative guards on. The corrected phase 2 head is 02af958b. The next operation is Scopes.List in the four-project Identity layout.

### Four-project Identity checkpoint at 09d291bd

- **A4 follow-up** · CI exposed a PUT response change after reloading PostgreSQL jsonb. The formatting regression failed before the fix. Return the submitted text for equal values and keep different values from a concurrent writer. All 110 Branding tests passed at f1882eb5. The equivalent parent for this checkpoint is a5c1ce34.
- **I1** · Characterization 13e8c738 preceded the first move df87dc90. The scope read still makes one catalog call. Both consumers now use the same projection (4aab5038). The eight pilot cases passed on both sides. Follow `ScopesList` from RegisterClient to the action and its tests with `python3 scripts/wallow-navigate.py http ScopesList`. The adjacent reads moved at 31351941.
- **I2–I4** · Bootstrap and user administration a5c178d0, organizations and settings 330503e3, membership and invitations 00916b81. The focused reads and setup run passed 116 cases. Keep TestSupport out of the SDK and require the previously registered development policy.
- **I5–I7** · Split platform and organization actions at 54b5012a. Keep observability with the latter (fff79eb4). The API key operations moved inside Identity at 1a03dff2. No handler, grant or account store changed. The focused middle batches passed 870 cases. Verify the persisted key again during M3.
- **I8–I11** · Recovery 1438767b, login and external tickets 75ee48af, MFA and session controls e466b996, authorization context f2f9f85a. Keep the four named OpenIddict adapters in place. The full Identity unit suite passed 1,866 cases after the moves. The test locator shares 40 explicit test-method entries across the five modules with the architecture suite. All other operations have a matching feature test directory. All 12 navigation tests and 326 architecture cases passed. The legacy action list is empty and removed.
- **Compatibility** · Compared the running four-project layout to ddb4f94b. All 166 verb/template and policy records (117 Identity), 47 event signatures with candidate handler names, 15 migration IDs, five module registrations and three serialized pruning jobs matched. The SDK check found all 156 operations and the TypeScript packages have no changes. The synthetic Inquiries write, list and authenticated key read succeeded. The only source changes after the descriptor capture were the isolated Branding response correction and test above.
- **Recovery** · Revert the latest operation with its tests, or restore a5c1ce34 for the entire phase. Recheck the full CI suites and real clients before accepting the runtime switch. Retain this four-project tree for rollback.

### Logout and runtime preflight at e5473a5a

- **I11.2** · The real browser reached the registered external client, denied consent with state intact, rejected an unregistered callback, then exercised S256 PKCE, discovery, signing keys, both audiences, refresh rotation and both userinfo methods. The first logout returned HTML but the browser blocked its cross-origin frame. A failing integration test pinned the content security policy. Permit only web origins registered for that session on the logout page. No redirect, authorization, cookie or CORS rule changed.
- The repeated Chromium run received the external client's iframe. Web sign-out ended the RP session and its old bearer and refresh credentials were refused. The API delivered back-channel logout. All 19 security header cases and both focused PostgreSQL logout checks passed. The stack used real Auth, Web, the example BFF, PostgreSQL, Valkey, loopback mail capture and local storage. Keep the client-credentials and isolated back-channel checks in the release gate.
- **M1.1–2** · The 326 four-project guards cover module discovery, project edges, domains, error catalogs, explicit adapters, missing action intent and a prohibited dependency. The runtime name comes from the registered module. Retain the ASP.NET Identity domain exception and the existing namespaces. Preserve seed/test friends, designer and migration IDs, plus the three job identifiers. The disposable combined project compiled before switching references. No new reference from another business module is needed.
- The MFA test fixture now uses the concrete ephemeral provider to satisfy CA1859 (ab7a142a). Keep e5473a5a as the four-project rollback point. Next switch the assembly, then independently repeat reader and client checks on the release build.

### Single runtime at fc25b4b7

- **M2.1–2** · Replaced four projects with Wallow.Identity. Controller, validator, job, domain and migration namespaces remain stable. Identity stays core, the registry returns one handler assembly and the seeder and unit tests retain friend access. All module error catalogs are checked against their declarations. The bootstrap validator test now counts registrations. No new package, public contract or storage schema was introduced.
- **M2.3** · The Hangfire serializer continues to write the three old names. The resolver accepts old and current names. The API compatibility and security-header subset passed 25 cases. M3 still needs an actual upgrade and rollback with jobs, a session, a key and pending envelopes.
- **Discovery** · The combined assembly exposed two ASP.NET requirement handlers to the former application-only Wolverine naming test. Scan registered handler assemblies, include static consumers and distinguish ASP.NET handlers by IAuthorizationHandler. The revised architecture run passed 324/324 with no skips. The original 326 lose three per-assembly isolation cases and gain one explicit single-runtime assertion. The SDK matched 156 operations. All 12 navigation checks and 44 guide checks passed. Updated instructions and examples are at 90780817.
- **Rollback** · Restore 983a3b06, the four-project checkpoint with the logout policy naming correction. Keep pending envelopes, Hangfire storage and data-protection keys. Verify the full release build and both reader directions before accepting this change.

### Upgrade and rollback at ef3c90d5

- **M3.2 and I7.2** · Ran the migration host and seeder twice on each of two disposable PostgreSQL 18.7 databases. One started empty. The other started with a backup taken immediately after the ddb4f94b process committed an inquiry and before Wolverine flushed. Compared the ordered IDs for the user, roles, organizations, API scopes, key, active session, OpenIddict scopes and clients, plus the 15 migration IDs. Every set matched across reruns and the populated set matched the pre-upgrade data. EF reported no pending Identity model change.
- The fixture used the original sign-in cookie, key and DP key ring, one additional synthetic active session row, three scheduled Hangfire jobs and three incoming envelopes. Both readers used the old key to retrieve the correct inquiry and the old cookie to return the same active session ID. The consolidated host ran all three jobs. The previous host read all three as succeeded. Replay of the same event ID on each version kept one durable in-app notification, zero pending incoming envelopes and zero dead letters. SMTP was deliberately unavailable in this recovery drill. Retry behavior here does not establish exactly-once mail delivery.
- **Contract probe** · The four-project and single-runtime applications each needed one scope-catalog query for the full list and one for an empty category. Both returned 401 for anonymous access and a malformed API key, and 400 for a malformed status request. The action and policy records, event signatures, serialized job names and migration histories matched the original capture. Only the Identity handler assembly list changed in the registry. Also exercised comment submission and a local signed PUT/GET round trip through HTTP. Reusing the upload URL for GET returned 403.
- Restore 983a3b06 as a unit if the runtime switch must be withdrawn. Retain the database, job store, encryption keys and envelope rows. After restart check pending and dead-letter counts, job states, session access and the number of notifications per event ID. Do not republish a recovered message manually.

### Runtime acceptance and feature discovery

- **M3.1** · The [clean Release run for ef3c90d5](https://github.com/bc-solutions-coder/wallow/actions/runs/52854127529) built the consolidated runtime. The fast suite passed 4,962 cases across 13 test assemblies, including 1,866 Identity cases and 324 architecture cases. Integration passed 450 across six assemblies, with 288 Identity and 117 API cases including `EveryDiscoveredHandler_Compiles`. The separate cross-tenant filter passed 206 cases across five assemblies. These are overlapping filters. The local Release build completed with zero warnings and errors.
- **V2.1** · From a clean checkout without generated build outputs, all 12 navigation tests passed. `python3 scripts/wallow-navigate.py http ScopesList` traced the Web registration form to GET /v1/identity/scopes, `Features/Scopes/GetApiScopes` and the query and controller tests. `python3 scripts/wallow-navigate.py http ApiKeysCreateApiKey` traced POST /v1/identity/auth/keys to `Features/ApiKeys/CreateApiKey` and its scope and controller tests. The 44-guide validator passed. The module guide, scoped instructions, command examples, messaging and navigation guides use the consolidated layout.
- **Review at 9e2a5acc** · Moved ten operation-only HTTP records next to their actions, preserving their public declarations. Retained explicit API versioning references and the standard test friend. Added assertions for scope ordering, platform metadata and exact categories. A new logout check failed for the trailing slash and passed for the canonical path. Both forms now use the session-specific frame policy. Recheck these fixes with the final release candidate. The four-project rollback and the tenant matrix remain unchanged.

### Acceptance at 0c64879a

**V1.1** · Tested `0c64879ab09dd9c9d93ee3778bbbffce6a95e0b0` with Identity core and all four optional modules enabled. The API integration suite also exercises disabled Inquiries and disabled Notifications. The clean Release build produced zero warnings and errors. The [CI run](https://github.com/bc-solutions-coder/wallow/actions/runs/52858430676) exercised these selections independently.

| Check | Result |
| --- | --- |
| Fast .NET tests | 4,962 passed in 13 assemblies, including 324 architecture and 1,866 Identity cases. |
| Integration | 457 passed in six assemblies, including 123 API and 289 Identity cases. |
| Cross-tenant filter | 206 passed in five assemblies. This overlaps the preceding suites. |
| Clients | 40 Auth, 11 Web and 13 cross-app cases passed. One opt-in registered trace was skipped. JavaScript checks, the packed external consumer and the fork smoke test passed. |
| Discovery | 156 SDK operations, 12 navigation tests and 44 guides. Read and write lookups reached their named tests from a clean checkout. |

The first local full run of this application revision passed 5,416 of 5,419 tests. Three tests failed despite passing the separate CI selections. None of the following test corrections changed the application.

- **SMS** · `NotificationDeliveryTests` hit its five-second timeout. The isolated tracking session saw the registration event arrive but timed out waiting for the handlers. The CI integration run had passed the same case. Commit `4058a59c` applies the neighboring integration tests’ 60-second tracking limit. It keeps the null provider, exactly one stored SMS, tenant, destination and sent status assertions. The isolated rerun passed.
- **Inquiry telemetry** · `Submit_EmitsOneSafeTerminalOutcome` missed the first measurement in three fresh processes. Initialize the activity source before registering the listener. Both outcomes passed in all three fresh processes after `6da1d1f1`.
- **Membership audit** · The leave audit handler completed in 61 ms. The tracker spent its 60-second budget on earlier work. Filtering old envelopes at `5dceaf05` still left new notifications queued behind that work. The approval audit completed in 29 ms but its notification timed out. A dedicated application host at `77d1672e` isolates these five tests. They now wait for every published event and verify the single stored audit, tenant and actor. All five focused cases passed.

An intermediate run hit a local Docker port collision while starting the slow-logout fixture. The logout budget and test remained unchanged. The isolated checkout of `77d1672e4245ebeaf9058ccbb2dd167c20a8b463` built with zero warnings or errors. Running `Configuration=Release ./scripts/run-tests.sh all` passed 5,419 cases across 14 test assemblies with no failures or skips. The slow-logout case passed within the original 10-second budget. The common fixture assembly has no tests.

The MVC method, route, controller, action and authorization records matched `ddb4f94b` for all 166 pairs. That includes seven protocol requests, the development action and both signed local file methods outside the SDK. All 47 event signatures, three serialized pruning job names and 15 migration IDs matched. Only the Identity handler assembly list changed. The comparison of candidate method names complements the enabled and disabled consumer tests in C1. The apps, generated SDK and packages have no diff against the baseline.

The Auth, Web and external client run used Chromium, disposable PostgreSQL, Valkey, local file storage and loopback mail. Denied consent preserved state and created no session. An unregistered callback failed. S256, key discovery, both audiences, refresh rotation and both userinfo methods succeeded. Web sign-out reached the external frame and back-channel endpoint and invalidated the bearer and refresh credentials. The seeded service account obtained an `inquiries.read` bearer token with the expected subject, tenant claim and API audience. The running API returned 200 for the inquiry list and 403 for the scope catalog using that same token. HTTP probes also submitted an inquiry and a comment, read using an API key, completed a signed upload and download, and received 403 for a GET using the PUT signature.

**V1.2** · Both readers returned 401 for anonymous scope access and a malformed key, and 400 for a missing status. A full and an empty filtered catalog read each issued one query on both versions. In a race, a stale transition returns the existing 422 error. A missing row remains 404.

The final review reproduced duplicate submissions and comments after a lost acknowledgement, a false 422 after a successful transition, and duplicate dispatch after rollback. See `CommitTimeoutDoesNotDuplicateOrRejectSuccessfulWrites`, `UnavailableCommitProofDoesNotTriggerAnotherSubmission` and `LosingTheProducerAfterCommitLeavesThreeRecoverableEnvelopes` in the API Inquiries integration suite. The writer checks the PostgreSQL transaction outcome before replay. An aborted attempt clears buffered envelopes. An unknown outcome or interrupted post-commit flush stops command replay. The transaction ID costs one additional scalar query per submission or comment attempt and fits into the existing status lock query. No schema change. The CA1064 correction kept the failure marker private and classified it as an I/O error.

#### Repeating the compatibility check

1. Use isolated PostgreSQL 18.7 and Valkey 9.2.2. Keep the same data-protection keys and synthetic tenant across versions. Run the migration and seeder hosts twice on an empty database and twice on a copy populated by `ddb4f94b`. Compare ordered IDs for the eight sets in M3 and all 15 migration IDs. Both passes matched.
2. For the populated copy, retain the original login cookie and a scoped API key outside Git. Include an active session row. Schedule all three pruning jobs and stop the writer after an inquiry and its envelopes commit, before dispatch. Confirm three incoming envelopes and three scheduled jobs in the backup.
3. Start the new reader. Check the saved inquiry with `GET /v1/inquiries` and the saved session with `GET /v1/identity/sessions`. Requeue the three jobs on the disposable instance, wait for success and replay the original event ID. Repeat the reads and replay with both previous readers. All returned the same row and active session, with one in-app notification, zero pending incoming envelopes and zero dead letters.
4. In the opposite direction, capture a backup from the new writer before dispatch. Restore a fresh copy for each previous reader. Both `ddb4f94b` and `983a3b06` accepted the key and cookie, ran the three jobs and recovered the queued work. Replaying the event left one durable notification in each copy. Mail was deliberately unavailable for this drill.
5. For a runtime rollback, pause affected writes and preserve storage, encryption keys, job state and envelopes. Restore the whole four-project build `983a3b06782bea501df02316578bb8351533b561`. Check the saved reads and recovery counters before resuming. Before re-enabling writes, carry over the post-switch commit recovery fix and reconcile ambiguous commits. Verify the logout policy for both trailing-slash forms. Never replay external mail blindly. The original `ddb4f94b` is only a compatibility fixture because it predates the delivery fixes.

#### Tenant handoff

**V2.2** · Start the separate evaluation from `77d1672e` (application code at `0c64879a`) with the [tenant matrix](#tenant-matrix-to-keep-through-both-migrations). Preserve one resolver per request. Use these controls in addition to the cross-tenant filter. Paths are relative to `api/tests`.

| Exercise | Expected outcome | Regression location |
| --- | --- | --- |
| `GET /v1/identity/scopes` with and without a resolved organization | Require the current permissions and tenant rules. Compare ordinary and administrative overrides. | `Modules/Identity/Wallow.Identity.IntegrationTests/OAuth2/TenantResolutionSourceTests.cs` and `Scopes/ApiScopesTests.cs` |
| `POST /v1/identity/auth/keys`, then `GET /v1/inquiries` | A scoped key sees its issuing tenant only. A wrong scope or revoked key cannot read. | `Wallow.Api.Tests/Integration/Inquiries/InquiryApiKeyTests.cs` |
| `POST /v1/inquiries/{id}/comments` with A/U, A/V and B/U connected | Only the intended recipient receives the public reply and preview. Reconnect and mute controls still apply. | `Wallow.Api.Tests/Integration/Inquiries/InquiryHttpTests.Realtime.cs` and `InquiryHttpTests.Email.cs` |
| Commit, restart, retry and switch tenant after success, exception or cancellation | No residual tenant, cross-tenant write or duplicate durable effect. | `Wallow.Shared.Infrastructure.Tests/Messaging/TenantJobScopeTests.cs`, `TenantRestoringMiddlewareTests.cs` and `Wallow.Api.Tests/Integration/Inquiries/InquiryDeliveryTests.cs` |

The registered browser-to-Grafana trace in `apps/wallow-web/e2e-cross-app/inquiry-observability.spec.ts` is opt-in. Standard CI omits it without the registered fixture and read token. The gateway registration and integration tests cover deletion, stale replay and recovery from an outage. CI also queries the bundled Grafana instance. This leaves the separate registered trace unverified.

The existing Wallow tenant pipeline remains in place. A separate HTTP request is a new command. External mail can be delivered twice if a provider accepts it and loses the acknowledgement. Ambiguous logo cleanup can retain an object for investigation. An old process-local signed file URL may need reissue after restart. These operational limits remain relevant to release review.

#### Phase exits

| Phase | Completed | Evidence |
| --- | ---: | --- |
| 1. Baseline | 7/7 | `ddb4f94b` supplied the contract capture and populated backup. #444 added tenant controls. |
| 2. Functionality | 9/9 | #445–448 corrected recipients, preferences, status contention and logo safety. #454 covered lost acknowledgements. |
| 3. Architecture | 9/9 | #449 checked 49 actions, verified actual consumer registration and exercised negative dependency examples. The final architecture suite passed 324 cases. |
| 4. Identity | 22/22 | #450–451 grouped 109 published actions and retained the eight additional requests. The real Auth, Web and relying-party journeys passed. |
| 5. Assembly switch | 7/7 | #452–453 loaded a single Identity runtime. Both four-project readers recovered the new writer’s data. |
| 6. Acceptance | 4/4 | All 5,419 local cases passed at `77d1672e`. The application CI, tenant matrix, both reader directions and the new contributor lookups are recorded above. |

#### Review order

Each PR targets the preceding branch, beginning with [#443](https://github.com/bc-solutions-coder/wallow/pull/443). Each workflow run used the listed branch head. The three test corrections build on #454. The closing PR adds their verification record. No merge or deployment was performed.

| PR | Scope | Head | CI |
| --- | --- | --- | --- |
| [#444](https://github.com/bc-solutions-coder/wallow/pull/444) | Freeze behavior and tenant isolation | `f1d4094c` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52848005327) |
| [#445](https://github.com/bc-solutions-coder/wallow/pull/445) | Scope comment and preview delivery | `87dbcd6e` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52848139048) |
| [#446](https://github.com/bc-solutions-coder/wallow/pull/446) | Respect stored email preferences | `8c6d32b5` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52848154747) |
| [#447](https://github.com/bc-solutions-coder/wallow/pull/447) | Serialize status changes | `843c5d07` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52848204766) |
| [#448](https://github.com/bc-solutions-coder/wallow/pull/448) | Protect the current logo | `f1882eb5` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52852271696) |
| [#449](https://github.com/bc-solutions-coder/wallow/pull/449) | Enforce ownership and event discovery | `a5c1ce34` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52852285470) |
| [#450](https://github.com/bc-solutions-coder/wallow/pull/450) | Group Identity operations and tests | `ab7a142a` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52853308610) |
| [#451](https://github.com/bc-solutions-coder/wallow/pull/451) | Allow logout frames for registered participants | `983a3b06` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52854002045) |
| [#452](https://github.com/bc-solutions-coder/wallow/pull/452) | Load one Identity runtime | `ef3c90d5` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52854127529) |
| [#453](https://github.com/bc-solutions-coder/wallow/pull/453) | Verify feature placement, scopes and logout | `9e2a5acc` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52856234011) |
| [#454](https://github.com/bc-solutions-coder/wallow/pull/454) | Recover uncertain commits | `0c64879a` | [Passed](https://github.com/bc-solutions-coder/wallow/actions/runs/52858430676) |

## Pattern for a single operation

Use the existing [module guide](../../architecture/module-creation.md) for Inquiries, Branding, Storage and Notifications. Identity passed through an intermediate layout so each capability could be reviewed before the assembly changed. For example, `ScopesList` follows these locations relative to `api/src/Modules/Identity`.

```text
Original layout at ddb4f94b
  Wallow.Identity.Api/Controllers/ScopesController.cs
  Wallow.Identity.Application/Queries/GetApiScopes/
  Wallow.Identity.Infrastructure/Repositories/ApiScopeRepository.cs

Phase 4
  Wallow.Identity.Api/Controllers/ScopesController.cs       route, auth, constructor
  Wallow.Identity.Api/Features/Scopes/GetApiScopes/ScopesController.GetApiScopes.cs
  Wallow.Identity.Application/Queries/GetApiScopes/        existing handler
  Wallow.Identity.Infrastructure/Repositories/ApiScopeRepository.cs

Phase 5 and current layout
  Wallow.Identity/Controllers/ScopesController.cs
  Wallow.Identity/Features/Scopes/GetApiScopes/
    ScopesController.GetApiScopes.cs
    GetApiScopesQuery.cs
    GetApiScopesHandler.cs
  Wallow.Identity/Repositories/ApiScopeRepository.cs

Both phases, relative to api/tests/Modules/Identity
  Wallow.Identity.Tests/Features/Scopes/GetApiScopes/
  Wallow.Identity.IntegrationTests/Scopes/ApiScopesTests.cs
```

Keep the original C# namespaces, controller name, method name and metadata. A partial class belongs in one assembly. Leave a shared policy in its service and a state transition on its aggregate. Move operation-only inputs, validators and mappings with the action when their assembly allows it. Keep shared types in one place. Add a handler only for a real request boundary. Do not manufacture a new event or contract to satisfy a folder convention.

**Guard against a premature switch.** `FeatureStructureTests.EveryConsolidatedControllerActionBelongsToOneFeature` becomes applicable when `ModuleLayout.IsConsolidated("Identity")` turns true. In phase 4, check opted-in Identity operations and reduce the legacy list with every batch. At M1, validate the complete list before changing the registry. Only the six OIDC action methods on Authorization, Logout, Token and Userinfo plus TestSupport.CreateIsolatedOrg may stay as explicit adapters. Assert their names, routes, verbs, environments and authorization independently. Userinfo uses one action for two verbs. Reject new exemptions.

### Copy for a step

```text
Complete <step ID> against <SHA>. Start with <route or event> and <owning test>.
Preserve <tenant, authorization, contract, state and delivery invariants>.
Change only <owner and necessary callers>. Run <focused commands> and compare <baseline>.
Record <tests passed, failures, exceptions, rollback SHA and next step>.
If a change requires new policy, schema or tenant-provider semantics, isolate that decision.
```

## Tenant matrix to keep through both migrations

Use this matrix twice. First run the cases with the current Wallow implementation. Later run the identical inputs and assertions against the proposed Finbuckle integration. Keep expected outcomes independent of library types. A known defect gets a regression test with the intended result.

| Boundary | What the regression test must prove | Starting points |
| --- | --- | --- |
| HTTP | Authenticated organization claims establish the tenant. An ordinary tenant role cannot override it. Exercise valid global-admin and operator overrides, malformed headers, region precedence, missing organization and endpoints allowing anonymous or organization-free access. Keep the Identity application-cookie exception scoped. | `Wallow.Api/Program.cs`, `TenantResolutionMiddleware`, `TenantResolutionMiddleware*Tests`, `OAuth2/TenantResolutionSourceTests` |
| API keys | Preserve authentication → API-key validation → tenant resolution → authorization. A valid key carries the correct tenant. Blank headers pass through. Invalid or mixed credentials fail. Check issuer, scope, expiry, revocation, cache and concurrent tenants. | `ApiKeyAuthenticationMiddleware`, `ApiKeys/ApiKeyLifecycleTests` |
| Data reads and writes | Query tenant A and B with the same logical data. Compare filtered results, insert stamps, rejected tenant changes, unresolved scope and reuse of a pooled context. Check the Identity context separately, including legitimate global records. | `IdentityDbContext`, `TenantAwareDbContextTests`, `TenantSaveChangesInterceptorTests`, `MultiTenancyArchitectureTests` |
| Messages | Keep the trusted envelope tenant across commit, restart and retry. Test a valid header, missing or malformed header with a body tenant, conflicting values and neither present. Validate scope before tenant-bound effects. Do not treat an HTTP override as a trusted message header. | `TenantStampingMiddlewareTests`, `TenantRestoringMiddlewareTests`, `InquiryDeliveryTests` |
| Jobs and caches | Resolve dependent contexts inside the tenant scope. Dispose it even on exception. A job for tenant B must never read tenant A’s settings, file keys, membership or cached authorization. | `ITenantContextFactory`, `TenantContextFactoryTests`, provider and settings suites |
| Realtime and notifications | Same account in two tenants, two accounts in one tenant, revoked session, reconnect and preference changes. Check the recipient, active tenant, content and number of sends. | `SseConnectionManagerTests`, `SseRedisSubscriberTests`, `InquiryCommentAdded*HandlerTests`, `EmailDeliveryServiceTests` |

During this goal, use the existing `ITenantContext` for reads, `ITenantContextSetter` at infrastructure boundaries and `ITenantContextFactory` for scoped background work. Preserve the current enforcement paths, model filters and save interceptor. Avoid introducing a parallel resolver, a new tenant base class, a new header interpretation or an additional source of tenant identity.

### Separate goal after acceptance

At the accepted revision, evaluate Finbuckle compatibility with the pinned .NET, ASP.NET Core, EF Core and Identity versions. Start with a disposable read-only HTTP example that exposes the same Wallow tenant context to a feature. Compare the old and candidate resolution results in separate test runs. A mismatch in authorization, tenant, data visibility or cleanup blocks replacement. Keep one authoritative resolver per request. Design EF, job, message and realtime integration separately after the read passes. Keep rollback to the accepted Wallow implementation available.

## Test gates and evidence

Run from the repository root with the pinned SDK and workspace dependencies. Use disposable infrastructure for integration and E2E. Run the relevant subset on each change and the entire release set at V1. For a full Release run, set `Configuration=Release` before invoking the test script.

```sh
# Prepare the checkout and verify discovery
dotnet restore api/Wallow.slnx
dotnet build api/Wallow.slnx --no-restore
python3 scripts/wallow-navigate.py check
python3 scripts/ci/test_wallow_navigate.py
./scripts/run-tests.sh arch

# Use the affected targets for each batch
./scripts/run-tests.sh kernel
./scripts/run-tests.sh shared
./scripts/run-tests.sh notifications
./scripts/run-tests.sh inquiries
./scripts/run-tests.sh branding
./scripts/run-tests.sh storage
./scripts/run-tests.sh identity
./scripts/run-tests.sh api
./scripts/run-tests.sh api integration
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration

# Candidate verification
./scripts/run-tests.sh all
dotnet build api/Wallow.slnx --configuration Release --no-restore
dotnet test api/Wallow.slnx --configuration Release --no-build --filter "Category=CrossTenant"
pnpm install --frozen-lockfile
pnpm check
./scripts/fork-smoke.sh
./scripts/e2e.sh
python3 scripts/ci/docs_check.py
```

Run the applicable module integration suite after persistence or message changes. The Identity shorthand selects the unit project. The separate Identity integration project covers the actual protocol and key flows. For any handler or registration change include the API integration suite for Wolverine compilation. The SDK check does not include signed local access, hidden auth endpoints or framework middleware. Test those over HTTP. A passing cross-tenant category does not prove coverage of a multi-session SSE regression.

### Phase exit record

```text
Phase and commit
Completed task IDs
Checked profiles, commands, pass/fail counts and CI link
Contract comparison and approved behavior differences
Tenant isolation, failure and recovery evidence
Last compatible SHA and tested rollback action
Unresolved blocker, owner and next step
```

The original #443 review used in-memory Redis callbacks and a fake email provider. It observed delivery to A/U and B/U and zero preference checks before a send. The permanent A1 and A2 tests now cover the real application paths and guard against both regressions.
