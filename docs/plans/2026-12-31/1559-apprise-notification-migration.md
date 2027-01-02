**status: active**

# Redesign Wallow notifications around a working delivery path

[Wallow source](https://github.com/bc-solutions-coder/wallow/tree/a9f7ff737f55817c7bc0b92b8ae01c2ff45b50d6) · [Apprise API](https://github.com/caronc/apprise-api/tree/d946c99b9f19b7bef3ed4bd35fa22a1f8baa5eda) and [core](https://github.com/caronc/apprise/tree/0760dedb6e9a67bebf52f1ee46a31d9e803b227e) 2.5.0 · Phases 1–5 verified locally · Phases 6–7 have live holds · Phase 8 handoff recorded

**Progress · 2027-01-02** — 32 of 37 tasks complete. ZeptoMail is **offline verified** for guest inquiry status email. Provider testing is deferred. The five remaining tasks need device, deployment or provider evidence. Customer delivery stays paused.

## What we are building

**The first milestone is a real inquiry status change that produces exactly one correctly addressed email in Mailpit.** Make the authenticated request, commit the change, publish the event, apply recipient policy, persist delivery work, send through Apprise and record the outcome. Fix each broken link as part of the work. A dormant producer is a defect to investigate in this flow, never a reason to substitute a simpler example.

Start by running Apprise against a local mail sink. A known-good legacy example, production traffic, a baseline collection period and a percentage rollout are unnecessary to demonstrate correctness. Use disposable fixtures and deterministic assertions. Keep customer traffic off until the relevant channel and release checks pass. Use controlled test accounts to verify live providers.

| Build order | Working result |
|---|---|
| 1 → 2 → 3 | Private test transport, a minimal C# delivery path, then one complete HTTP-to-inbox reference test |
| 4, 5 and 6 | Apply the proven design to other email, SMS and push flows. These tracks can proceed independently after 3 |
| 7 | Test security, failure recovery and real providers for each enabled route. A blocked push platform does not block verified email |
| 8 | Remove superseded code, finish operating guides and record support decisions per channel |

**Ownership.** Wallow owns business intent, tenant and user identity, authorization, preferences, content, device registrations, inbox, realtime events, delivery history and retries. Apprise owns provider connections, credentials and submission for supported routes. Start with one reusable typed C# client in Notifications. Keep provider syntax out of domain events and clients. Extract a package only after another app demonstrates the need.

**How to close a task.** Record the responsible engineer, source revision, test command, observed destination, redacted evidence and result. The delivery team owns fixes for a failing reference path. Mark unfinished channel work blocked with a named owner, next test and review date. A mock response proves request shape. Only independent sink or provider evidence proves receipt.

## Phase 1 — Connect Apprise to a local mail sink

**Lead** Platform and QA. **Requires** a disposable development or CI environment.

- [x] **1.1 Start the test stack.** Use a dedicated `apprise-mailpit` service based on Mailpit from [local Compose](../../../docker/docker-compose.yml) and [the isolated test stack](../../../docker/docker-compose.test.yml). Add an opt-in Apprise service, readiness checks and teardown. Verify both API and core versions in the image and pin its digest. Keep the test stack off production networks, with no live credentials or external delivery.
- [x] **1.2 Provision one email route.** Use the [saved YAML template feature](https://github.com/caronc/apprise-api/blob/d946c99b9f19b7bef3ed4bd35fa22a1f8baa5eda/README.md#L644). Enable authentication and templates, disable stateless delivery, and keep management separate. Create a locked test login and exactly one tagged SMTP service. No recipient defaults, hidden copies or environment substitution. Use a single test profile for this first check. Exercise multi-app isolation in 7.1.
- [x] **1.3 Prove delivery at the sink.** Make two authenticated requests with different synthetic addresses, including a mixed-case plus alias. Query Mailpit by unique marker. Assert one envelope recipient and correct sender, subject and body each time. Fail on extra messages. Check missing destination, incorrect login and unknown route with zero outbound sends. Save a repeatable smoke test. Keep the existing Identity mail fixture separate. Give the Apprise route exclusive access to the dedicated SMTP sink.

**Exit gate** A clean environment starts, accepts a dynamic destination, produces the expected SMTP envelope and tears down without a live account.

**Verified locally** · Platform and QA · Wallow `14a613f8` · `./scripts/test-apprise.sh`

Apprise API and core both reported 2.5.0. The dedicated Mailpit received one message for `Guest+case@example.org` and one for `Another.User@example.net`. Both had the expected SMTP envelope, sender, subject and HTML. Missing recipient, invalid login, unknown configuration, unknown tag, all tags and omitted tag each returned an error. The mailbox stayed at two messages. The runner removed the disposable stack.

**Implementation review.** A per-configuration status request timed out during the first run. The test now checks the permissions directly. The sender received HTTP 403 when reading or replacing the configuration and could still send through the locked route. The reviewers confirmed the fix. The test counts accepted messages at the sink. It does not count connection attempts or exercise Wallow’s C# delivery path.

Example saved test configuration with service names resolved on the private Compose network.

```yaml
template:
  - recipient
urls:
  - mailto://apprise-mailpit:1025?from=notifications@example.org&retry=0:
      - tag: email
        to: ${RECIPIENT}
```

Send authenticated JSON to `POST /notify/wallowtest` with `Accept: application/json`. Keep the Basic credential outside the payload.

```json
{"tag":"email","template":{"recipient":"Guest+case@example.org"},"title":"Inquiry reviewed","format":"html","body":"<p>Your inquiry is now Reviewed.</p>"}
```

## Phase 2 — Build the smallest reliable delivery path

**Lead** Notifications backend. **Requires** the Phase 1 endpoint for the integration test.

- [x] **2.1 Define the delivery contract.** Extend internal [email delivery](../../../api/src/Modules/Notifications/Wallow.Notifications/Channels/Email/Delivery/EmailDeliveryService.cs) with a stable operation ID, explicit purpose, owning scope, policy class, sender profile and optional user, type and expiry. Separate the routing purpose from preference type. Validate one mailbox, authorize the request and decide send or suppress. Keep shared callers compatible. Do not switch the [global SMTP registration](../../../api/src/Modules/Notifications/Wallow.Notifications/Registration/NotificationsModuleExtensions.cs) for every email.
- [x] **2.2 Implement a reusable client and email adapter.** Map a trusted route to the configured host, path, tag and named template fields. Use a typed `HttpClient`, server-held authentication, bounded responses, timeout and cancellation, no redirects or automatic POST retries. Permit HTTP only on the isolated test network. Reject lists, header controls, remote attachments and arbitrary template keys before I/O. Preserve exact SMTP local-part case separately from [lowercased lookups](../../../api/src/Modules/Notifications/Wallow.Notifications/Domain/Channels/Email/ValueObjects/EmailAddress.cs). Return the outcomes below.
- [x] **2.3 Persist one operation and its destinations.** Reuse [NotificationsDbContext](../../../api/src/Modules/Notifications/Wallow.Notifications/Persistence/NotificationsDbContext.cs) and the existing message entities. Add a migration and snapshot. Save a unique parent keyed by owning scope, source operation, purpose and channel, its message and all original destination rows in one transaction. Include empty sets. Uniquely constrain each destination within its parent. Keep route revision outside the key. A concurrent duplicate reloads the winning set. Never add newly eligible recipients on replay. Retain a minimal operation marker through the longest supported replay window even after payload erasure. Test replay after deletion for sent and originally empty sets. Reject out-of-window replays without independent reconciliation.
- [x] **2.4 Dispatch from committed rows.** Use the delivery rows as the durable queue. A worker scans due work, claims with a bounded lease and concurrency token, commits an attempt, sends outside the database transaction and saves the result against that token. Use a restricted query returning due tenant IDs, then a fresh bound scope per tenant. This first implementation handles tenant work only. Add separate platform dispatch in 4.4. Index tenant, state and due time. Store protected destination reference or snapshot, policy context, generation where applicable, timestamps, next attempt and sanitized reason. Recheck eligibility, expiry and active route immediately before sending.
- [x] **2.5 Give one worker retry ownership.** Keep managed writes and dispatch off by default on existing installations. Provide independent controls for selecting new work and pausing pending sends. Pin an immutable authorized route revision at enqueue. Exclude managed records from [the legacy retry job](../../../api/src/Modules/Notifications/Wallow.Notifications/Jobs/RetryFailedEmailsJob.cs) and its repository query. Avoid duplicate attempts from Wolverine redelivery, HTTP policies, SMTP disconnect retries, gateway retries or scheduled push commands. Reclaim only expired claims demonstrably before dispatch. If transmission may have begun, set Unknown and require reconciliation. Test concurrent claims, worker death, zero-recipient replay and two distinct valid operations.

**Exit gate** A test of the actual C# client and PostgreSQL worker reaches Apprise and Mailpit. Duplicate commands, a changed recipient set and restarts cannot produce an additional automatic send. The worker records suppressed, failed and uncertain cases distinctly.

**Verified locally** · Notifications backend · Wallow `2f461e34` · `./scripts/test-apprise.sh --managed`

The C# test ran the EF migration and worker against PostgreSQL and the locked Apprise route. Mailpit received one message each for `Guest+Case@example.org`, `Person@example.net` and `tenant2@example.org` in addition to the two transport checks. It received no extra mail during concurrent dispatch, replay, recovery, preference changes or route replacement. The database retained receipts after payload deletion. A downgrade with existing receipts failed safely.

**Implementation review.** The test caught a streamed JSON request that the pinned gateway rejected. The client now supplies a content length. The worker rechecks the lease, route and policy after committing an attempt. Fast tests cover delayed commits, malformed acknowledgements, bounded retries and distinct blocked, failed, suppressed and unknown outcomes. Both deployment switches default to off. Producers must preserve the source ID and timestamp within the 30-day replay window. Phase 3 connects the inquiry producer.

### Delivery outcomes

| Evidence | Required behavior |
|---|---|
| Policy denies, user opted out, route intentionally disabled or content expired | Suppress before sending. Record a safe reason and zero accepted deliveries |
| One authorized route reports valid success | Mark transport acceptance. Record provider delivery separately when independently confirmed |
| Invalid input or proven permanent rejection | Fail with a sanitized reason. No retry |
| Credential, profile or tenant mismatch | Block and alert. Never choose a default tenant or sender |
| Confirmed temporary non-acceptance | Schedule bounded backoff on the same authorized revision and within expiry. Cap of three total attempts, including the first. Honor trusted retry hints |
| Ambiguous 424, malformed result, timeout after dispatch, lost acknowledgment or crash after send | Record Unknown. Reconcile with independent evidence before any retry. Never automatically switch providers or infer outcomes from log text |

## Phase 3 — Make inquiry status email work end to end

**Lead** Inquiries and Notifications with QA. **Requires** phases 1 and 2. This is the first feature to demonstrate.

- [x] **3.1 Write the HTTP journey first.** Seed two tenants, a New inquiry, a mixed-case guest mailbox, an authorized writer, a same-tenant reader and unauthorized observers. Start the real API, PostgreSQL, Valkey, Wolverine, worker, Apprise and dedicated test sink. Open authenticated [event streams](../../../api/src/Wallow.Api/Endpoints/SseEndpoint.cs) at `/events?subscribe=Inquiries` for each observer and confirm subscriptions before sending the request. Call [the authenticated endpoint](../../../api/src/Modules/Inquiries/Wallow.Inquiries/InquiriesController.cs) with `PATCH /v1/inquiries/{id}/status` and `{"newStatus":"Reviewed"}`. Assign a unique inquiry ID. Record any failure at the first broken link. A synthetic event alone cannot close this task.
- [x] **3.2 Repair the producer.** Trace [the status command](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus/UpdateInquiryStatusHandler.cs), [aggregate](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Domain/Entities/Inquiry.cs) and [outbox](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Messaging/InquiryEventWriter.cs). Prove which code actually dispatches. Persist the authorized transition with one stable ID, timestamp, tenant and submitter snapshot. Atomically enqueue one integration event in the Inquiries outbox following [the Branding pattern](../../../api/src/Modules/Branding/Wallow.Branding/Persistence/Repositories/ClientBrandingRepository.cs). Repair or replace missing dispatch and eliminate duplicate publishing. Guard the update by original status or row version in [the EF mapping](../../../api/src/Modules/Inquiries/Wallow.Inquiries/Persistence/Configurations/InquiryConfiguration.cs). Two writers starting from New must produce one committed update, one conflict, one event and one mail. Verify a rollback emits nothing.
- [x] **3.3 Bind the recipient to the tenant.** Extend [the contract](../../../api/src/Modules/Inquiries/Wallow.Inquiries.Contracts/Events/InquiryStatusChangedEvent.cs) compatibly to carry the authoritative tenant and stable transition ID. Validate trusted envelope metadata against the owning scope in both email and SSE handlers. [Tenant restoration](../../../api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/TenantRestoringMiddleware.cs) alone cannot establish ownership. Reject empty or contradictory scope and missing inquiry or address. Add a typed status-change purpose to [the email handler](../../../api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquiryStatusChangedNotificationHandler.cs). Snapshot the submitted mailbox and optional submitter ID separately. For this flow, use the submitted address and never substitute an account mailbox. For a linked user, apply both [wildcard and type preferences](../../../api/src/Modules/Notifications/Wallow.Notifications/Services/NotificationPreferenceChecker.cs). For a guest use the authorized transactional reply policy. Recheck any [later account link](../../../api/src/Modules/Inquiries/Wallow.Inquiries/EventHandlers/Identity/EmailVerifiedInquiryLinkHandler.cs) through the owning module’s contract before sending. If linked, apply the current veto without expanding or redirecting the original audience. Test different account email, opt-out and linking after enqueue.
- [x] **3.4 Complete the assertions.** Expect HTTP 200 and one committed Reviewed transition, one logical operation, one accepted attempt and one Mailpit message with the chosen sender, exact submitter, inquiry ID and New → Reviewed text. Replace the [status handler’s](../../../api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/InquiryStatusChangedSseHandler.cs) `inquiries.read` literal with [PermissionType.InquiriesRead](../../../api/src/Shared/Wallow.Shared.Kernel/Identity/Authorization/PermissionType.cs). [SSE filtering](../../../api/src/Wallow.Api/Services/SseConnectionManager.cs) checks exact permission membership. Verify actual `InquiryStatusUpdated` delivery via Valkey to the same-tenant reader and zero delivery to both unauthorized and other-tenant streams, including during mail failure. Poll observable state with a deadline. Verify the next valid transition generates a new notification.
- [x] **3.5 Prove recovery and negative cases.** Test a missing inquiry, no write permission, foreign tenant, invalid or repeated transition and rolled-back save with zero new mail. Replay the same integration event without HTTP context. Restart after commit, interrupt before send, then simulate a lost response after Mailpit receipt. Assert one final email, an unknown result for ambiguous acceptance and no automatic replay. Stop Apprise and assert no SMTP bypass. Fix every broken link and make this journey required in CI.

**CI task for 3.5.** Run [`./scripts/test-notification-journey.sh`](../../../scripts/test-notification-journey.sh) to launch a disposable override of [test Compose](../../../docker/docker-compose.test.yml) using the [E2E runner](../../../scripts/e2e.sh) conventions. Explicitly start the optional Apprise and dedicated sink services. Include internal names in both proxy exclusion variables. Enable the new path only for this purpose. Use production-like durability outside Testing, real claim scopes and the actual background worker. Keep login SMTP on the existing Mailpit. Prevent Wallow from reaching the Apprise-only SMTP sink. Correlate one authorized request at ingress with exactly one receipt. Inspect both sinks for duplicates. Tear down on failure too.

**Exit gate** From a clean start, the actual HTTP journey passes twice with fresh data. Every negative case is proven against the sink and database. No direct SMTP bypass, pre-published event or mocked application handler can satisfy this gate.


**Verified locally** · Inquiries, Notifications and QA · Wallow `12d36eb3` · [`./scripts/test-notification-journey.sh --no-build`](../../../scripts/test-notification-journey.sh) with the Release build

Before the fix, the authenticated PATCH returned HTTP 200 and saved Reviewed without recording an email operation. The aggregate had collected a domain event without dispatching it. The status command now publishes once through the Inquiries outbox. The [journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/NotificationJourneyTests.cs) checks both durable consumer envelopes in the producer transaction before the in-memory flush. It exercises Kestrel with synthetic credentials and real authorization, tenant resolution, Wolverine, PostgreSQL, Valkey and the hosted worker in Development.

Two clean runs each produced one SMTP receipt for the first PATCH, from `notifications@example.org` to `Guest+Case@example.org`. The authorized reader saw the inquiry ID and new status. The two excluded streams received only their test markers. Both runs finished with five messages at the Apprise sink and zero at the login sink, including a recovered pre-send claim and a lost response after acceptance. The lost response and stopped Apprise both left `Unknown` with no scheduled retry. Each run recorded four accepted messages, four suppressions and two unknown outcomes. Removing a route quarantined the next email event. The authorized reader still received the update. Live delivery remains off by default.

**Implementation review.** The team found that local queues need explicit durability, Wolverine may resolve EF dependencies before restoring the tenant, and a rolled-back publish can leave buffered deliveries. The handlers opt into separate durable queues, the worker and queue bind fresh tenant scopes and each transaction attempt gets a fresh outbox. The tests force a failed commit, one retryable commit error, competing writes, opt-outs and late account linking. The API contract and SDK now describe HTTP 409. The schema downgrade locks the transition table and refuses to drop committed receipts. The fixture deletes its key even if Compose teardown fails. The [testing guide](../../development/testing.md#inquiry-status-notification-journey) covers the isolated fixture.

## Phase 4 — Complete email and Identity workflows

**Lead** Notifications and Identity. **Requires** the working reference journey in Phase 3.

- [x] **4.1 Apply the pattern to ordinary mail.** Exercise inquiry submission to the configured admin, public comments to the submitter, organization creation, member addition and removal, and verified-email welcome messages. Repair the actual producers. Encode untrusted content and links. Test internal comments yield no submitter email. Check submitted and comment SSE permission literals against the actual permission model. Do not broaden the internal-comment audience. Verify in-app notifications persist before realtime updates, including unread, archive and permission checks.
- [x] **4.2 Implement security and admin notices.** Cover role and password changes, access requests, client and organization suspension and organization deletion. Snapshot authorized recipients before access disappears. Use a single batch in [access requests](../../../api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/AccessRequestedNotificationHandler.cs) and [suspension mail](../../../api/src/Modules/Notifications/Wallow.Notifications/Delivery/IdentityMailDelivery.cs). Deduplicate before saving the full set, including empty sets. Keep one independent send and outcome per recipient. Test A, B, A with B failing and replay never re-sending A. Define required and optional notices per purpose. Recheck user and type preferences including wildcard rules. Route legitimate platform-owned Identity events explicitly, never through a guessed tenant.
- [x] **4.3 Complete shared email methods.** Preserve [IEmailService](../../../api/src/Shared/Wallow.Shared.Contracts/Notifications/Email/IEmailService.cs) and define the completion and failure contract for existing callers. Test enrolled sender overrides, Unicode, HTML, a 500-character subject, MIME types, filenames, exact attachment bytes and the 10 MiB cap including multipart overhead at ingress. Use `template[recipient]` and `attach`. Protect file references until the operation finishes and expire temporary copies. No replay of missing files or attachment-free substitutions.
- [x] **4.4 Support platform-owned mail explicitly.** [Magic links](../../../api/src/Shared/Wallow.Shared.Contracts/Identity/Events/MagicLinkRequestedEvent.cs) and OTPs can have no tenant. [Existing email storage](../../../api/src/Modules/Notifications/Wallow.Notifications/Persistence/Configurations/EmailMessageConfiguration.cs) requires one. Add a separate protected platform message store and due-work query in Notifications, sharing the delivery state machine. Allow only trusted Identity operations explicitly classified as platform-owned. No fallback from missing tenant data, synthetic tenant or unrestricted tenant query. Test login without ambient context, restart, discovery, claim and isolation from tenant workers in both directions.
- [x] **4.5 Make bearer-token mail safe.** For verification requests, password resets, invitations, magic links and OTPs, have Identity provide an operation reference, authoritative deadline and non-consuming validity check. Reject expired, superseded and revoked sends. Never extend validity for retries. Verify atomic redemption under concurrent attempts. Fix the separate reads and deletes in [PasswordlessService](../../../api/src/Modules/Identity/Wallow.Identity/Services/PasswordlessService.cs) where required. Race delivery against replacement and assert stale credentials cannot be redeemed. Keep links, credentials and codes out of telemetry and protect retained content.
- [x] **4.6 Demonstrate every email flow.** Drive each of the [18 email event handlers](../../../api/src/Modules/Notifications/Wallow.Notifications/EventHandlers) from its business trigger with the relevant sender, policy and audience. Include callbacks and successful authentication using captured test mail. Record the resulting operation and independent receipt. Run negative, replay and disabled-module cases. Repair failures before marking a flow supported.

**Exit gate** All 18 email cases and both shared methods have passing evidence or an explicit blocker that keeps that flow incomplete and disabled on the new path. No silent SMTP fallback.

**Verified locally.** Both processes of the inquiry fixture passed. The private sink received seven messages across normal delivery, concurrency, restart, submission, public reply and an intentionally lost acknowledgement. The application Identity fixture received six platform and nine tenant messages, zero legacy messages and zero dead letters. Captured credentials completed account verification, password reset, magic-link and OTP sign-in, and invitation acceptance. Reusing a sign-in ticket did not set another cookie. The two shared methods passed independent SMTP checks, including byte-for-byte comparison at the 10 MiB limit.

**Implementation and evidence.** Phase 4 follows the consolidated modules on main (`feda9d40`). All production switches remain off by default. Apply the three new migrations, share the key ring and provision a separate approved route for each purpose and policy. The [rollout guide](../../../api/src/Modules/Notifications/README.md#identity-and-shared-email-rollout) covers compatibility, retained receipts and upload limits.

| Business trigger | Local evidence for each route |
|---|---|
| Submit an inquiry, change its status, add a public reply (3) | [HTTP journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/NotificationJourneyTests.cs) and [replies](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/NotificationJourneyTests.Replies.cs). Match administrator and submitter receipts to committed facts. Check no submitter message for an internal comment, inbox authorization, independent streams and recovery. |
| Register, verify email, request and complete a password reset, request a magic link and an OTP (6) | [Anonymous account journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/IdentityMailJourneyTests.cs). Follow links and codes from raw mail, verify the welcome and password-change notices, exchange tickets for cookies and check there are no tenant deliveries. |
| Create an organization, request access, invite, join, change a role, remove a member, suspend a client, suspend and delete the organization (9) | [Tenant service journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/TenantMailJourney.cs). Bind the newly created tenant, match each operation to its authorized mailbox, accept the mailed invitation and check that the operation is no longer valid. |
| Submit HTML and submit an attachment (2 shared methods) | [Shared method receipts](../../../api/tests/Modules/Notifications/Wallow.Notifications.Tests/Infrastructure/Delivery/ManagedEmailJourneyTests.Shared.cs). Verify sender selection, Unicode, MIME type, filename, exact bytes, the 10 MiB boundary and no resend. |

Run [the managed transport fixture](../../../scripts/test-apprise.sh) with `--managed`, then [the application fixture](../../../scripts/test-notification-journey.sh) once without arguments and once with `--identity`. The managed fixture isolates the delivery worker with a controlled Identity reader and checks all fifteen Identity purposes across a restart. The application fixtures use real producers and independent Mailpit evidence. CI runs the same commands against Release output. These tests establish local delivery to a private sink. Live provider acceptance is part of Phase 7.

**Team review and limits.** The queue verifies the full audience against Identity before accepting work. Rendering failures before a POST are blocked, and uncertain transport results require reconciliation. Inbox previews require both the intended owner and read permission. Legacy SMTP diagnostics omit subjects, mailboxes and provider text. A failed receipt recheck affects only the intended recipient. Sign-in tickets bind to the account ID and security stamp, so a reassigned mailbox cannot inherit an outstanding ticket. Shared sends use an in-memory attachment snapshot and never retry on uncertainty. Only delivery work following durable publication survives a crash automatically. A process failure between an Identity business commit, the protected Valkey write and event publication may need operator reconciliation or credential reissue. A replacement can race an in-flight send, so Identity must reject stale redemption even if the old message arrives.

## Phase 5 — Implement safe SMS

**Lead** Notifications and Identity with QA. **Requires** Phase 3. Independent of email expansion and push.

- [x] **5.1 Define the welcome behavior.** The [registration handler](../../../api/src/Modules/Notifications/Wallow.Notifications/EventHandlers/UserRegisteredNotificationHandler.cs) passes the event and original tenant header to the welcome queue. The [external registration](../../../api/src/Modules/Identity/Wallow.Identity/Features/Account/CompleteExternalRegistration/AccountController.CompleteExternalRegistration.cs) and [user management](../../../api/src/Modules/Identity/Wallow.Identity/Services/UserManagementService.cs) publishers supply no verified phone. Keep this route dormant. A controlled fixture must prove that one verified, consented recipient can qualify and that disabled, unverified or opted-out registrations yield zero acceptances. Leave phone collection and login OTP unchanged.
- [x] **5.2 Implement a single-number adapter.** Use the [managed SMS adapter](../../../api/src/Modules/Notifications/Wallow.Notifications/Delivery/AppriseSmsAdapter.cs) to send one plain body without a title and one `template.phone` to a locked route. Require a canonical plus-prefixed number with 10–14 ASCII digits. The [Apprise parser](https://github.com/caronc/apprise/blob/0760dedb6e9a67bebf52f1ee46a31d9e803b227e/apprise/utils/parse.py#L526) accepts a narrower range than Wallow and [Twilio can fall back to the sender](https://github.com/caronc/apprise/blob/0760dedb6e9a67bebf52f1ee46a31d9e803b227e/apprise/plugins/twilio.py#L432). Reject unsupported lengths, lists and the enrolled sender before I/O.
- [x] **5.3 Prove addressing and receipts locally.** Capture final To, From and body after plugin expansion. Check invalid numbers and suppressions against the gateway attempt count. Exercise Unicode, 1,600 characters, segment limits, opt-outs, replay, competing claims and uncertain results. Block routes requiring a provider SID. Carry sandbox, billing and handset verification into the release gate before any live enablement.

**Exit gate** The adapter demonstrates exact routing, consent enforcement and failure behavior. Keep the business route dormant if there is no approved producer. Track unverified number coverage and provider receipts separately.

**Local evidence** · Notifications, Identity and QA · [SMS fixture](../../../scripts/test-apprise-sms.sh) · [test cases](../../../api/tests/Modules/Notifications/Wallow.Notifications.Tests/Infrastructure/Delivery/ManagedSmsJourneyTests.cs)

The pinned Apprise API and core 2.5.0 sent seven prepared forms to the isolated [Twilio capture](../../../scripts/ci/apprise_sms.py). Five direct adapter cases covered 10–14 digits, including 1,600 ASCII and 1,600 Unicode characters. The PostgreSQL worker added one welcome to the verified fixture and one uncertain attempt. The simulated provider 429 produced a gateway 424. Replaying the event and restarting the worker did not repeat the POST. The fixture made no live provider calls.

**Team review.** The tenant publisher now stamps the original header. Verification binds the registration time, checks current ownership and consent generation, and reads the local grant and vetoes together after external verification. A pause before submission or a proven rejection releases the reservation. Uncertain attempts retain it. [Fast tests](../../../api/tests/Modules/Notifications/Wallow.Notifications.Tests/Infrastructure/Delivery/ManagedSmsTests.cs) cover opt-out during verification, stale routes, interrupted dispatch, segment accounting and the trusted throttle retry cap. The [operating guide](../../../api/src/Modules/Notifications/README.md#sms) lists the migration, deployment switches and release conditions.

**Blocked for live use** · Identity and Product own the missing verification and consent source. Operations and QA own sender enrollment, provider opt-out enforcement, cost reconciliation, a sandbox run and an authorized handset check. Review at Phase 7 before enabling any SMS route. A workflow requiring a Twilio SID stays blocked until a supported receipt integration exists. No automatic expansion to 7–9 or 15 digits.

## Phase 6 — Implement push by platform

**Lead** Mobile and Notifications with Security. **Requires** Phase 3. Run the platform tracks independently after 6.1 and 6.2.

- [x] **6.1 Build per-device dispatch.** Start with [the current-user test action](../../../api/src/Modules/Notifications/Wallow.Notifications/PushDevicesController.cs). Authorize tenant, user and notification type. Bypass `LogPushProvider` on managed suppressions. Preserve the self-test contract of 204 for opted-out or empty audiences and 409 only when registrations exist but none is eligible because of unavailable Web Push keys. These suppressed or unavailable cases must yield zero provider acceptances. In a mixed set, still deliver to eligible native devices. Freeze eligible registrations in one operation. Include a registration generation because [reactivation can reuse an ID](../../../api/src/Modules/Notifications/Wallow.Notifications/Persistence/Repositories/DeviceRegistrationRepository.cs). Recheck generation, active state, user and policy before sending or deactivating a device. Test concurrent partial outcomes, transfer, reactivation and late responses. Aggregate device outcomes deterministically without losing partial failures.
- [x] **6.2 Own the credential lifecycle.** Keep [tenant push administration](../../../api/src/Modules/Notifications/Wallow.Notifications/PushConfigurationController.cs) authoritative. Extend storage and [the factory](../../../api/src/Modules/Notifications/Wallow.Notifications/Services/PushProviderFactory.cs) for either legacy encrypted credentials or a managed profile reference. Provision and validate profiles outside the send client, then activate by revision. Disable, delete and revoke across workers and gateway replicas. Test failed provisioning, drift, queued work after revocation and removal of retired keys.
- [ ] **6.3 Implement Firebase.** Use service-account OAuth and the matching tenant project. Map `template.token` to one stored registration token. Reject topics, lists and client-selected projects. Verify project isolation, OAuth refresh, device registration refresh, Android foreground, background and offline delivery. Require structured evidence for token deactivation and transient failures. Do not assume a generic 424 means an invalid device.
- [ ] **6.4 Choose a native Apple path.** Verify authentication and bundle ID for direct APNs independently. Confirm the configured bundle is used as the APNs topic. Prove either Apprise through Gorush using the correct Apple environment and token or an approved client move to FCM with newly issued registrations. Test on an actual device, including rejected tokens, rotation and account switching. Never pass an APNs token as a Firebase token.
- [x] **6.5 Preserve browser delivery semantics.** Use [direct Web Push](../../../api/src/Modules/Notifications/Wallow.Notifications/Services/WebPushProtocol.cs) while validating alternatives. Apprise accepts an inline subscription but [caps TTL at 60 seconds](https://github.com/caronc/apprise/blob/0760dedb6e9a67bebf52f1ee46a31d9e803b227e/apprise/plugins/vapid/__init__.py#L259) versus 86,400. Require matching signers per key ID, safe HTTPS and DNS, no redirects, 3,993-byte limit, intact title, body and local click path. Prove 404/410 deactivation and 429/5xx retry with Retry-After. An extension needs an owner and an upgrade test.
- [x] **6.6 Exercise the consumer lifecycle.** Build a disposable SDK and BFF consumer with a service worker using the [browser guide](../../development/browser-push.md). Test the organization-wide audience, permission, tab-closed receipt, offline periods beyond 60 seconds, same-origin clicks, key rotation and resubscription. Remove the server association before logout or account change. Reconcile failed unsubscribe on return.

**Exit gate** Each supported platform passes on real devices, including revocation and delivery outcomes. A test push proves transport coverage. Product triggers need their own end-to-end tests. Leave an unproven platform disabled or on a separately verified direct route.

**Local implementation** · [Managed rollout](../../../api/src/Modules/Notifications/README.md#managed-push-rollout) · [Provision and revoke a native revision](../../../scripts/provision_apprise_push.md) · [Server fixture](../../../scripts/test-apprise-push.sh) · [Chromium journey](../../../packages/testing/scripts/browser-push/journey.mjs)

Notifications owns the authenticated self-test, frozen audience, eligibility and per-registration leases. Identity verifies active membership, user and organization. The [worker](../../../api/src/Modules/Notifications/Wallow.Notifications/Delivery/PushDispatchWorker.cs) rechecks after reserving an attempt. Mixed outcomes remain visible and terminal operations discard the protected payload. Keep both managed switches off for live traffic. Drain old envelopes before applying the migration.

| Platform | Implemented locally | Still required before live use |
|---|---|---|
| Firebase | A locked Apprise profile uses service-account OAuth and one token. The capture checks two projects and short-lived credentials. | Mobile tests actual Android registration and refresh, account changes, foreground, background and offline delivery. Operations verifies the deployed project, ingress, mounts and revocation on every replica. |
| Native Apple | Apprise hands a single APNs token to an environment-specific Gorush route. Direct APNs separately signs provider JWTs with the tenant key and uses the configured bundle. | Mobile proves both the intended bundle and Apple environment on authorized hardware, including invalidated tokens, refresh, rejection, rotation and account switching. Operations verifies Gorush credentials and revocation. |
| Browser | Direct encrypted Web Push retains its one-day TTL. The disposable SDK and BFF consumer exercises permission, organization scope, signers, logout and recovery. Chromium receives an injected event after a 61-second offline interval with all consumer tabs closed. | QA repeats the [device checklist](../../development/browser-push.md) with real subscriptions and the supported browsers. The local fixture simulates identity, subscription, delivery and clicks. |

**Team review.** Normalize Apple token casing and reject pre-existing aliases that require ownership reconciliation. A refresh invalidates stale Apple feedback. Recheck the approved route and revision, never log tokens or response bodies, and limit retries to confirmed rejections. The pinned gateway can reduce distinct provider failures to 424. Mark those attempts unknown, keep the device active and do not retry. Native profiles carry title and body only. A local click path is supported on direct Web Push. A request already in flight may complete after a policy change. No live route or product trigger is certified by these checks.

**Follow-up review.** The [mobile checklist](../../../scripts/notifications/acceptance.md#mobile-trials-63-and-64)
covers both platforms. Registration and delivery reject lists, topics and
wrong-platform native tokens. Managed Firebase requires one two-part token.
Legacy direct Firebase keeps the single-part format but checks the returned
message resource. Direct Apple responses must match the request ID. Check
revocation timestamps against the latest registration. Carry ambiguous
direct results into inventory and block cutover even after a later device
succeeds. Concurrent legacy writers can still replace an aggregate. Verify
each attempt independently. Neither native route has real device approval.

## Phase 7 — Prove reliability and safe operation

**Lead** QA and Operations with Security. **Requires** the relevant working channel. Apply the shared controls before the first production release.

- [ ] **7.1 Enforce a private production boundary.** Enable `APPRISE_AUTH_REQUIRED=yes` and `APPRISE_ALLOW_TEMPLATES=yes`, disable stateless calls with `APPRISE_STATELESS_MODE=disabled`, and use locked application credentials. Verify effective settings on the deployed artifact and prevent network paths around ingress. Require TLS, separate service credentials, approved destinations and least privilege per application, environment and trust boundary. Restrict key mounts and egress. At ingress bind caller identity to the authorized route, reconstruct a single allowed request, reject tag expressions, duplicate fields, query or header overrides, arbitrary URLs and streams. Disable completion webhooks and remote uploads. Return sanitized outcomes. Exercise two apps with different senders. Test swapped credentials and direct endpoint access with zero upstream sends on rejection.
- [x] **7.2 Test failure and recovery.** Run isolated PostgreSQL, real background jobs and Wolverine with production durability settings. [Testing skips durability policies](../../../api/src/Wallow.Api/Program.cs). Exercise pooled tenant scopes, restarts, concurrent claims, revoked credentials, queue starvation, bounded provider load, revoked user access or replaced devices, duplicate envelopes, HTTP 424 after acceptance and cancellation. Verify every outcome against the sink. Confirm no dropped or repeated automatic sends outside the documented uncertainty cases.
- [ ] **7.3 Instrument and protect content.** Report accepted, rejected, suppressed, unknown, retries, oldest pending age and latency by route and channel. Agree on capacity and expiry budgets before live enablement. Exercise alerts and incident ownership. Remove payload logging, including disabled providers. Protect [message bodies](../../../api/src/Modules/Notifications/Wallow.Notifications/Persistence/Configurations/EmailMessageConfiguration.cs), envelopes, dead letters, temporary files and backups. Test retention, expiry and deletion using synthetic markers. Ensure traces and exports contain no credentials, personal data or links.
- [x] **7.4 Package supported configurations.** Wire endpoint, secret reference, purpose selection, route revision and send pause through [production Compose](../../../docker/docker-compose.production.yml), [launcher checks](../../../wallow), [deployment bundle](../../../scripts/deployment-bundle.sh), environment examples and validation. Make SMTP inputs conditional on an actual direct route. Test disabled, managed, mixed and direct-only installations where supported. Fail closed on invalid enabled profiles. Keep the API usable during provider outages.
- [x] **7.5 Rehearse pause, upgrade and restore.** Fence old workers, deploy additive schema and compatible readers before new writes. If older work exists, reconcile all tenants, orphaned failures and queued commands before enabling workers. Use two distinct builds that understand managed deliveries. Block older workers and the legacy retry query before enabling managed writes. Switch new work to a different authorized route while pending work stays pinned. Hold if no safe route exists. Never silently move queued attempts or restore a revoked revision. Pause affected routes and preserve uncertain attempts on rollback. Before restoring, prevent egress outside the restored system and fence the former deployment. Reconcile the recovery interval and reapply revocations before resuming. A snapshot taken before a successful send must not repeat it.
- [ ] **7.6 Verify each real provider.** ZeptoMail is offline verified for `InquiryStatusChanged.Guest` at `a9f7ff73`. Defer Zoho sandbox and live testing until the owner schedules a controlled trial. Keep the flow blocked. For each provider trial, use approved test accounts and controlled destinations. Check domain authentication, bounce handling, latency, provider limits, correct device or mailbox and response to failure. For any existing live traffic, demonstrate continuity and safe recovery before changing routing. For new flows, use deterministic tests and controlled delivery evidence. No production volume target is needed. Stop a release on wrong recipient, authorization failure, duplicate or leaked data.

**Exit gate** A release record identifies the tested build, route revision, independent receipt, failure results, recovery owner and unresolved exceptions. Shared safety failures block all affected routes. Per-channel gaps stay isolated.

### Implementation evidence and release holds

The production package includes a [send-only TLS gateway](../../../scripts/gateway/README.md), [operator procedure](../../../scripts/notifications/README.md), [data handling contract](../../../scripts/notifications/privacy.md) and [per-route evidence check](../../../scripts/notifications/release.py). Existing traffic stays on its authorized transport until the release owner has verified the candidate.

| Area | Implementation and checks | Still required before enabling a real route |
|---|---|---|
| Boundary | [The isolated gateway test](../../../scripts/test-notification-boundary.sh) starts the pinned application behind TLS, verifies two senders and counts upstream calls. The [packaged inspector](../../../scripts/gateway/check_runtime.py) checks runtime restrictions, mounts, network roles, approved hostname and peers. Rejected requests caused zero submissions. Mailpit received the long Unicode title and exact 10 MiB attachment. Synthetic SMS and native captures verified provider selection. | Security must verify the actual certificate, independently approved origin, sender network, host egress restrictions and provider allowlists. |
| Recovery | [The application journey](../../../scripts/test-notification-journey.sh) uses the Development host with production Wolverine policies, a real worker, PostgreSQL, two processes and a private sink. The test covers replay, restart, provider outage and lost acknowledgement. In [the managed mail fixture](../../../scripts/test-apprise.sh), cancellation and a 424 injected after acceptance each left a single Mailpit receipt and an Unknown outcome through restart and replay. The 107-tenant rotation, version checks, expiry and shared upload saturation passed in focused tests. | Rehearse the proposed concurrency and latency budgets against each deployed provider. |
| Privacy and monitoring | The worker exports route and channel totals, oldest pending age, retries and latency. It counts overdue queues and rising unknown and rejected outcomes. Scan readiness distinguishes an empty queue from stale data. Unknown outcomes remain visible beyond 24 hours. Synthetic markers exercise protected mail, Wolverine bodies, dead letters and deletion. Review [the retention limits](../../../scripts/notifications/privacy.md). | Operations must verify key retention, encrypted storage and backup separation, alert delivery and acknowledgement by a named owner. Approve expiry and capacity for each route. |
| Packaging | [The deployment matrix](../../../scripts/test-notification-deployment.py) extracts the release bundle, renders all four modes and runs the compiled API preflight offline. It rejects unsafe profiles and verifies emergency fencing and the archive marker. | The release pipeline must repeat the checks against imported images on the target architecture. |
| Cutover | The [two-build rehearsal](../../../scripts/test-notification-upgrade.sh) ran the prior and candidate managed email workers in both directions. The [SQL exercise](../../../scripts/notifications/rehearse.sh) separately rejects unresolved jobs and commands, including ambiguous direct push. | Repeat with each proposed pair on isolated copies of the actual hosts. Verify external fencing, migrations, key recovery, revocations and reconciliation for every producer, channel and tenant. |
| Real providers | The [release record](../../../scripts/notifications/release.example.json) starts blocked. The checker binds evidence to the environment, flow, candidate, rollback build, channel, route hash and revision. It checks provider-specific results, negative receipts and on-call acknowledgement against the agreed budget. | The recovery owner must independently verify actual recipients, authorization, provider limits, failure handling and continuity. All live proofs remain open, including physical Android, Apple and browser delivery. |

**Team review.** Check outstanding jobs on every explicit cutover, including changes within the same mode. Reject unpaused rollback and verify restore markers again during API startup. Recheck pinned work on resume while allowing an intentionally paused channel to remain queued. Protect the settings snapshot against reloads. Recheck a push claim immediately before dispatch. Use the configured Twilio HTTP client and disable unattended legacy SMTP retries in production. Enforce credential separation and a separately approved origin. Treat direct delivery failures as requiring manual reconciliation.

### Task 7.5 rehearsal · 2027-01-01

The [driver](../../../scripts/notifications/UpgradeJourney.cs) ran against the
archived production code at `8fb8beaf` and `6f446d74`. These commits have
different Notifications implementations and the same schema. Both candidate
migration steps checked for pending migrations before the current guard.
The previous process exited before each handover. The new reader refused to
resume without the retiring route. Old and new messages kept separate
authenticated senders. After revocation, rollback preserved an unknown
acknowledgement and drained only authorized backlog.

An encrypted pre-send snapshot replaced the disposable PostgreSQL store.
The guard refused unreviewed resume. Quarantine was single-use. Replay of
the original source produced no second message. Mailpit independently
confirmed four exact receipts including sender, destination and content.
Three sources absent from the snapshot remained on an external hold list
with producers stopped. Keep those holds until each producer can enforce
them. This completes the local managed email rehearsal. The real deployment
must repeat it with its own hosts, backups and external controls.

**Review corrections.** Run migration-only processes before both guard
checks, verify the same hostname on every sender network, use the reviewed
inventory directory, and distinguish malformed registrations from active
ownership conflicts. The [runtime policy tests](../../../scripts/ci/test_notification_runtime.py)
cover undeclared peers, network roles and shared identities.

### Task 7.6 · ZeptoMail offline verified · 2027-01-02

Inquiries and Operations can use the [isolated pilot](../../../scripts/zeptomail.md)
as the offline check for `InquiryStatusChanged.Guest`. A fresh source build
at `a9f7ff737f55817c7bc0b92b8ae01c2ff45b50d6` passed
`python3 scripts/test-zeptomail.py offline`. The [guest journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/ZeptoMailJourneyTests.cs)
changed one inquiry from New to Reviewed over HTTP. Wallow queued one
operation. Apprise and the TLS relay handed exactly one matching message to
Mailpit. The login mail server stayed empty. All 14 [pilot tests](../../../scripts/ci/test_notification_zeptomail.py)
passed. [CI](../../../.github/workflows/ci.yml) runs the offline pilot using
the Release build. A local rerun is optional.

**Provider testing deferred.** No Zoho credentials, external SMTP connection
or real mailbox were used. This result covers only the guest status flow.
Keep [its release decision](../../../scripts/notifications/flows.csv) blocked.
When the owner resumes testing, confirm the sandbox Agent and inspect its
processing log. Separately verify live delivery to one controlled inbox,
zero copies at the negative control, SPF, DKIM, DMARC, bounces, latency,
limits and recovery under the [provider checklist](../../../scripts/notifications/acceptance.md#provider-acceptance-76).
Neither the offline receipt nor a sandbox log authorizes customer delivery.

### Work possible without owner input

Start with direct push because a lost outcome can hide an uncertain send
during cutover. These follow-ups use synthetic data and disposable
infrastructure. They do not change the five open tasks or their release criteria.

| Task | Independent engineering work | How to verify it |
|---|---|---|
| 6.3 and 6.4 · Direct push | Reproduce and fix the [legacy handler](../../../api/src/Modules/Notifications/Wallow.Notifications/Features/DeliverPush/DeliverPushHandler.cs) race identified in Phase 6. Preserve an uncertain device outcome when another device succeeds concurrently. | Race two writers in PostgreSQL in both completion orders. Confirm the uncertainty survives restart and still blocks cutover. |
| 7.1 · Gateway | Extend the [Docker boundary test](../../../scripts/test-notification-boundary.sh) through the full caller attachment sequence. | Pass inspection before attaching the caller and again with the approved caller. Attach an undeclared peer, require rejection with zero submissions, then remove it and recheck. |
| 7.3 · Monitoring | Connect the [queue signals](../../../scripts/notifications/README.md#observe-and-respond) to a disposable alert receiver. | Simulate missing scans, stale data, a growing backlog and unknown outcomes. Assert alert firing, deduplication across replicas, recovery and absence of sensitive fields. |
| 7.6 · SMTP | Turn the separate six-case SMTP experiment into a repeatable CI test of the [relay](../../../docker/zeptomail-relay/relay.py) on an isolated TLS socket. | Verify acceptance, wrong password, certificate mismatch, explicit refusal, lost acknowledgement and failed QUIT after acceptance. Block a second attempt in each case. |

### Operator handoff

Use the [acceptance checklist](../../../scripts/notifications/acceptance.md)
and [blocked record procedure](../../../scripts/notifications/README.md#verify-each-real-provider).
The five live decisions below need the deployment or account owner. No
automatic check can grant consent, verify a physical receipt or authorize
a production change.

| Task | Required input and evidence |
|---|---|
| 6.3 | An approved Firebase project and Android device. Verify real OAuth renewal, rotation, token refresh, foreground, background, offline, wrong project and account switch. |
| 6.4 | A signed iOS app on a physical iPhone, bundle, environment and authorized key. Verify Gorush and any retained direct path, credential rotation, token rejection and account switch. |
| 7.1 | Approved DNS, certificate, host, network peers, allowlists and egress policy. Run the inspection before and after attaching the paused API. Independently test bypass and relay isolation. |
| 7.3 | A named recovery owner, on-call responder and approved latency, cost, retention, expiry and capacity limits. Exercise real alert delivery, measured acknowledgement, data deletion and backup key custody. |
| 7.6 | ZeptoMail sandbox and live trials are deferred. When testing resumes, supply a controlled account, destination and negative control for each route. Verify provider limits, receipt, failure, continuity and recovery. Keep SMS disabled without verified consent and STOP handling. |

## Phase 8 — Simplify and hand over

**Lead** Backend and Operations. **Requires** Phase 7 evidence for each route being finalized.

- [x] **8.1 Resolve each route.** Mark each business flow verified, blocked, deliberately disabled or retained direct with a reason. Capture affected profiles, owner, next test, decision date and evidence. Confirm remaining legacy queues, scheduled jobs and unknown outcomes are accounted for. A suppressed or inactive route never counts as successfully delivered.
- [x] **8.2 Remove obsolete code safely.** Once no deployment, retry, rollback or supported fork needs a provider, revoke its obsolete credentials and remove adapters, packages, duplicate jobs, flags and health checks. Remove transitional schema only in a separate reviewed change after reconciliation. Recheck an installation without retired secrets. Preserve verified direct transports for capability gaps.
- [x] **8.3 Document and repeat.** Update the Notifications guide, deployment examples and support runbook for route provisioning, replays, unknown outcomes, key rotation, restore and troubleshooting. Recreate the inquiry journey from a clean checkout. Configure a second isolated test application without copying provider logic. Run the release suite and record limitations. Repeat contract tests on each Apprise upgrade.

**Exit gate** Every supported flow works by its own acceptance criteria. Remaining limitations have owners. Removing all direct providers is a separate capability decision. It is never required to declare a verified direct Web Push implementation functional.


### Phase 8 handoff · 2027-01-01

**Repository decisions.** The [flow register](../../../scripts/notifications/flows.csv)
covers 37 combinations of trigger, audience and transport. The owner and next
test apply to each row. Separate the guest and preference policies even when
they use the same gateway account. [Coverage tests](../../../scripts/ci/test_notification_handoff.py)
compare the register with the event receivers, example routes, shared methods,
platforms and image pins.

| Decision | Scope and evidence |
|---|---|
| Blocked (24) | Twenty managed event audiences, two immediate shared methods and two native self-tests need controlled provider evidence. |
| Deliberately disabled (1) | Registration lacks an approved verified phone and affirmative consent. Keep welcome SMS suppressed. |
| Retained direct (12) | Five legacy transports, the managed worker's direct Web Push transport and six Wallow inbox or realtime paths. Keep compatible direct readers until every deployment, fork and rollback target has been reviewed. |
| Verified for live delivery (0) | No live account, handset or provider was used. The [evidence checker](../../../scripts/notifications/release.py) binds a record to one known external flow. It rejects disabled flows. The operator decides on activation after reviewing the actual evidence. |

**Retirement.** The host removes the old SMTP schedule in every mode.
[Persisted jobs](../../../api/src/Modules/Notifications/Wallow.Notifications/Jobs/RetryFailedEmailsJob.cs)
remain readable and exit without sending. Direct SMTP erases the protected
copy after one terminal result. The retry query, retry setting and unused
global push defaults were removed. No currently required transport,
credential or database column was retired. The [installation checks](../../../scripts/test-notification-deployment.py)
cover managed and disabled profiles with every direct SMTP setting removed.

**Operations.** Run the [read-only inventory](../../../scripts/notifications/inventory.sql)
on every migrated store with egress fenced. The [rehearsal](../../../scripts/notifications/rehearse.sh)
checks pending work, ambiguous outcomes, local suppression, schedules, dead
letters and quarantined data. The [support guide](../../../scripts/notifications/README.md)
covers provisioning, replay, rotation, recovery and the complete upgrade suite.
The [second application](../../../scripts/gateway/README.md#add-a-second-application)
uses a separate network, login, sender and recipient. It calls the same gateway
without provider code.

**Team review.** Reviewers found residual retry state, simulated acceptance,
orphaned empty-audience push work, incomplete direct SMS credentials, two
missing flow decisions and gaps in the release and recovery checks. The fixes
distinguish a local suppression from a failed provider attempt. Direct push
records can still combine multiple device attempts. Operations must review
each device separately. The invitation test checks both the expired and
renewed links. The Apple token fixture now starts before the canonical
token constraint. The shared integration host disables direct SMTP, while
the isolated journey uses its own mail sink.

**Local evidence.** The [inquiry journey](../../../api/tests/Wallow.Api.Tests/Integration/NotificationJourney/NotificationJourneyTests.Replies.cs)
passed across two processes from a clean checkout at `da167304`. The sink
recorded eight messages, including separate member and guest replies and
one submission whose acknowledgement was lost. Neither public reply
contained the internal note. The separate Identity journey also passed.
Managed mail, SMS, push, the isolated reports application, all four
installation modes and the PostgreSQL restore rehearsal passed. The
Release cross-tenant filter passed 217 tests. Chromium used injected
events. Native push and SMS used synthetic provider responses.

**Release suite follow-up.** The initial solution run reported 5,688
passes, 13 failures and six opt-in skips in the individual test assemblies.
All 13 failures passed on rerun. The four affected seeder cases exposed a
missing Identity dependency. The [seeder](../../../api/src/Wallow.SeederService/SeedMailIssuer.cs)
now discards organization and membership notices without issuing receipts.
Two passes over a newly migrated PostgreSQL store left two organizations,
one membership and zero email operations or messages. The other failures
involved the old warning logger test, invitation renewal assertions and
Docker port collisions. The rebuilt suites passed 799 notification tests,
34 seeder tests, ten affected Identity cases and 34 targeted API checks.
All six opt-in cases passed through the dedicated fixtures. The entire
solution was not rerun as a single command after the corrections.

**Open release work.** Operations must inventory each real deployment, attach
the restricted counts and disposition of every unknown and confirm rollback
compatibility. Security owns obsolete credential revocation once the last
authorized consumer is gone. Preserve the transitional schema for a separate
reviewed reconciliation. The physical device and live operational gates in
Phases 6 and 7 remain open. No production cutover is implied by the repository
checklist.

## Engineering checks

Use [Wallow’s API guide](../../../api/AGENTS.md) and [messaging rules](../../architecture/messaging.md). Keep each module’s persistence private, expose one EF context per handler chain, use explicit tracking for mutations and never call one handler from another. Verify handler discovery and public infrastructure registrations. Stage compatible producers and consumers together.

| When | Checks and evidence |
|---|---|
| Each backend change | `./scripts/run-tests.sh notifications` and `./scripts/run-tests.sh arch`. Include targeted Inquiries tests for the reference path |
| Handler or dependency changes | `./scripts/run-tests.sh api integration` including handler generation. Run `./scripts/test-apprise.sh --managed` and `./scripts/test-notification-journey.sh` |
| Guest inquiry status email | `python3 scripts/test-zeptomail.py offline` checks one matching Mailpit receipt and zero login mail. Use `--no-build` with current Release output. |
| SMS | `./scripts/test-apprise-sms.sh` against a locked profile and a synthetic Twilio capture |
| Identity mail | `./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration` and login, verification, invitation and recovery journeys |
| Production notification boundary | `./scripts/test-notification-boundary.sh`, `python3 scripts/test-notification-deployment.py --assembly api/src/Wallow.Api/bin/Release/net11.0/Wallow.Api.dll` and the PostgreSQL restore rehearsal in `./scripts/test-apprise.sh --managed` |
| Deployment or UI changes | `pnpm lint:env`, disposable Compose validation and deployment smoke tests for configuration changes. Run `pnpm check` and relevant client journeys when clients change |
| Release | `./scripts/run-tests.sh all`, CI `Category=CrossTenant` coverage, clean install, failure drill and supported consumer journeys. Store sanitized evidence against the route revision |

## Open implementation decisions

| Owner and deadline | Decision | Safe behavior pending proof |
|---|---|---|
| Identity, 4.4–4.5 | Define non-consuming validation, authoritative expiry and concurrent redemption | Hold unverified sensitive routes |
| Identity and product owner, 5.1 | Approve a verified phone source and explicit consent before enabling registration SMS | Leave registration SMS suppressed without a verified destination |
| Backend, 5.3 | Verify any extension beyond 10–14 digits and integrate required provider receipts | Block unsupported numbers and any flow requiring unavailable evidence |
| Mobile and Operations, 6.3–6.6 | Confirm device feedback, Apple environment and real browser delivery | Verify Firebase and Gorush on handsets and direct Web Push in supported browsers. Keep each unproven route disabled |
| Operations and Security, 7.1–7.6 | Set retention, throughput, availability, incident and support requirements for live operation | No customer traffic until relevant controls and recovery pass |


## Team review and dispositions

Three independent reviewers checked this redesign against Wallow’s source, then rechecked the corrections. The review covered backend and data integrity, channel and Identity behavior, and platform and release safety. The following fixes apply to the **plan**. Completion still requires the runtime evidence in each task.

| Finding | Revised tasks | How to verify the fix during implementation |
|---|---|---|
| D1 · SSE permission mismatch | 3.1, 3.3, 3.4 | Use the canonical permission and authenticated streams. Only the permitted reader receives the event |
| D2 · Concurrent status changes | 3.2 | Race two writers. Only one commits and publishes |
| D3 · Test host and SMTP bypass | 3.1–3.5 | Use durable infrastructure, observe Apprise and check both sinks |
| D4 · Replay after payload deletion | 2.3, 7.3 | Replay sent and empty sets after erasure. A minimal retained marker prevents new sends |
| C1 · Guest and account linkage | 3.3 | Check a different account address, wildcard opt-out and linking after enqueue |
| C2 · Login without a tenant | 4.4 | Restart and claim trusted platform work independently of tenant workers |
| C3 · Multi-recipient batching | 4.2 | One frozen batch with a duplicate and partial failure never drops a recipient or resends a success |
| C4 · False acceptance | 5.1, 6.1 | Disabled transports count zero successes. Verify 204, 409 and mixed-device behavior |
| R1 · CI fixture isolation | 1.1–1.3, 3.5 | Explicitly start the test service and dedicated sink. Stop Apprise and prove no direct bypass |
| R2 · Production defaults | 7.1 | Verify effective authentication, locked access, disabled stateless calls and no alternate network path |
| R3 · Old jobs and route changes | 2.5, 7.4, 7.5 | Change new routing with queued work, pause workers and roll back without duplicate delivery |
| R4 · Unnecessary prerequisites | 1.2, 3.1, 7.1 | Start with a single local profile. Test a second app later. Require each check only once it exists |
