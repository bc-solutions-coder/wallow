**status: active**

# Wallow implementation goal

Complete the Wallow architecture migration in `bc-solutions-coder/wallow`. Implement all six phases, 27 steps and 58 tasks in the [execution checklist](2115-architecture-transition.md). Continue through verification, code review and the GitHub workflow authorized by the goal prompt. Deliver a working, tested modular monolith that contributors can extend by following a neighboring feature and its tests.

## Start and resume

1. Check the current branch, worktree, applicable repository instructions and the latest state of PR #443. The original review used `ddb4f94b`. If the PR has merged, use the current integration branch containing the changes. If it is still open, build on its current head and target the appropriate parent branch. Preserve unrelated edits. Keep the migration on dedicated branches.
2. Use `docs/plans/2026-12-30/2115-architecture-transition.md` as the progress record. Its original version is on the local branch `docs/wallow-migration-template` at `a83bf7c2`. If the branch is absent, use the checklist included in the portable goal file. Retain newer work and verify existing checkmarks against the accepted revision.
3. Start at R1 or the earliest unfinished step whose prerequisites pass. Resolve ordinary implementation decisions using the codebase and tests. Work through all phases without pausing for routine approval. Use parallel agents for independent investigations, tests or reviews when useful. Coordinate edits and have one owner integrate each change.
4. After each step, update the task checkboxes and record the revision, test results, behavioral differences, rollback point and next task. Resume from that record after interruptions. Fix failed checks before continuing dependent work. If a decision affects access rights, data integrity or a public contract, isolate it and continue unaffected work while it is resolved.

## Preserve the architecture and behavior

- Keep Inquiries, Branding, Storage, Notifications and Identity in one deployable application. Aim for one runtime per business module. Move Identity by capability under its existing projects before switching assemblies. Preserve API keys inside Identity and keep OpenIddict in charge of the protocol.
- Put each business operation near its tests. Keep domain decisions and persistence inside the owning module. Use contracts for actual consumers. Preserve shared services that own reusable behavior. Avoid forwarding handlers, cross-module implementation references and speculative abstractions.
- Keep asynchronous effects reliable through the existing durable messaging paths. Protect the public HTTP and event contracts, SDKs, tenant isolation, schema, migration history, active sessions and persisted job identities.
- Keep the current tenant pipeline throughout this goal. Reuse the tenant matrix for future work. Leave Finbuckle installation and integration for a separate goal.
- Fix the two reproduced delivery failures first after baseline capture. Test the same user connected in two tenants and a linked submitter with muted email. Resolve internal visibility, concurrent status writes, logo replacement failures, event discovery and feature test gaps as specified. Keep behavior fixes separate from file moves.

## Verify and deliver

- Add characterization tests before structural moves and failing regression tests for defects. Exercise relevant unit, integration, architecture and browser suites. Use disposable PostgreSQL and Redis-compatible services. Prove guards reject invalid dependencies. Never weaken assertions, skip required cases or relax authorization to obtain a green build.
- Keep changes reversible, use focused conventional commits and review each phase independently. Update scoped instructions, READMEs, architecture guides, test discovery and CI paths where needed. Verify that a new contributor can trace a read and a write.
- When the invoking prompt explicitly requests GitHub delivery, push the working branches, open or update focused PRs and track CI through completion. Use stacked PRs for dependent work if needed. Investigate failures, fix causes within scope, address valid review findings and rerun affected checks. Keep the PRs ready for human review. Never merge, deploy, publish a release or modify live data.
- Require evidence for every phase exit, the final clean build, real tenant isolation, old-client journeys, upgrade and rollback. Do not count an earlier green run as proof of a later revision. If blocked, report the exact task, evidence and remaining work. Finish with PR links, final commits, completed tasks, checks, material decisions and residual risks.
