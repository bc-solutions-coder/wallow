**status: active**

# Rebuild tenant isolation from main

Start at `feda9d409b3a94eab718216ceaed5862c09ca603` on `feature/441-rebuild`.
The [recovery record](https://github.com/bc-solutions-coder/wallow/issues/441#issuecomment-8311103072)
identifies the missing source. Treat previous results as test specifications.
Use [#441](https://github.com/bc-solutions-coder/wallow/issues/441) for dependencies,
acceptance criteria, the live checklist and new evidence. Push and verify each
commit before updating the ticket. Keep #441 open through Phase 5.

Retain the approved policies in #258–#260 and the original negative controls from
2.1–2.4. Rebuild the Option C slice against the current module layout. Check
isolation, current authorization and replay safety before promoting each path.
Recheck earlier delivery issues against pushed code. Close #277 and #278 once
deletion and replay pass. Leave capacity qualification and release to #279.

## 2.5 · Implement Option C through one complete vertical slice

- 2.5.1 · Integrate the pinned v11 source
- 2.5.2 · Design the typed owner model
- 2.5.3 · Bind one verified HTTP tenant
- 2.5.4 · Close the detached-write gap
- 2.5.5 · Establish scope before delivery
- 2.5.6 · Exercise Inquiries end to end
- 2.5.7 · Remove duplicate pilot bindings

## 3.1 · Centralize registration and Identity verification

- 3.1.1 · Promote the pinned source build
- 3.1.2 · Provide one scoped source
- 3.1.3 · Own the directory in Identity
- 3.1.4 · Wire the host pipeline

## 3.2 · Make EF isolation the default for module persistence

- 3.2.1 · Classify every EF model
- 3.2.2 · Bind every read and pool checkout
- 3.2.3 · Enforce tracked ownership
- 3.2.4 · Protect every mutation path
- 3.2.5 · Verify installation and migration tooling

## 3.3 · Bridge Wolverine and Hangfire into verified v11 scopes

- 3.3.1 · Deploy compatible readers first
- 3.3.2 · Migrate transactional writers
- 3.3.3 · Separate scheduled scopes

## 3.4 · Isolate shared services across two replicas

- 3.4.1 · Partition caches and limits
- 3.4.2 · Reauthorize live subscriptions
- 3.4.3 · Audit the verified scope
- 3.4.4 · Verify the foundation

## 4.1 · Replace the organization mapping with tenants and products

- 4.1.1 · Model Tenant, Product and Client
- 4.1.2 · Rebuild first-run setup
- 4.1.3 · Expose bounded administration
- 4.1.4 · Implement admission and delegation
- 4.1.5 · Switch active products safely

## 4.2 · Issue product credentials and enforce live revocation

- 4.2.1 · Register application clients
- 4.2.2 · Bind consent and user tokens
- 4.2.3 · Give machines their own authority
- 4.2.4 · Enforce revocation

## 4.3 · Apply Finbuckle isolation to Storage and Branding

- 4.3.1 · Constrain storage ownership
- 4.3.2 · Secure object lifecycle
- 4.3.3 · Scope branding and fallback
- 4.3.4 · Verify asset management

## 4.4 · Migrate Notifications, push and Inquiries

- 4.4.1 · Scope inbox and preferences
- 4.4.2 · Bind fan-out and retries
- 4.4.3 · Own device subscriptions
- 4.4.4 · Follow a push into the app
- 4.4.5 · Assign inquiry ownership
- 4.4.6 · Verify review and delivery

## 4.5 · Restrict personal keys and telemetry in Identity

- 4.5.1 · Implement personal-key policy
- 4.5.2 · Verify key validation and revocation
- 4.5.3 · Bind ingestion credentials
- 4.5.4 · Verify queries and exports

## 4.6 · Verify independent native clients and APIs

- 4.6.1 · Register native applications
- 4.6.2 · Exercise a real native flow
- 4.6.3 · Register an external API
- 4.6.4 · Verify independent resource servers

## 4.7 · Apply the first sharing contract and aggregate safely

- 4.7.1 · Manage metadata grants
- 4.7.2 · Enforce shared reads
- 4.7.3 · Import permitted data
- 4.7.4 · Authorize the resulting report

## 4.8 · Revoke and purge without reactivating an owner

- 4.8.1 · Start product deletion
- 4.8.2 · Replay product cleanup
- 4.8.3 · Start tenant deletion
- 4.8.4 · Verify tenant purge
