**status: active**

# Make Wallow documentation reliable for contributors and agents

Track progress and decisions in [#433](https://github.com/bc-solutions-coder/wallow/issues/433).
The [reviewed tree](https://github.com/bc-solutions-coder/wallow/tree/9d6e807f9f221606faf66ca434a0963cfafa5c36)
is the baseline. Check the implementation again before changing each claim.
Use the ticket for completion evidence so this plan never becomes a second operating guide.

## Current scope and changes to the audit

The baseline table below records the original review. The following decisions supersede
the affected recommendations and retain their original source links in #433.

- Consolidate all 28 legacy instruction files into [one entry point](../../../AGENTS.md)
  and scoped guides for the API, apps, packages, Docker and docs. This replaces the
  original recommendations to update 14, condense eight and keep six. Redirect links,
  tests, diagnostics and discovery settings. Keep instruction files out of DocFX.
- Replace six platform-specific roles with six [Codex agents](../../../.codex/agents/).
  Keep model selection and permission enforcement in the parent session. Put shared
  requirements in portable instructions, the Identity decision and the issue guide.
  Retire the old plugin setting and duplicate skill links. Keep the Playwright suites.
- Remove the platform-specific handoff and Git hook installers. Keep the portable
  handoff and both search skills. Reconcile local skill edits with the lockfile.
  Keep 18 imported skills and two local skills discoverable. Restore optional tools
  from [the pinned inventory](../../agents/skills.md) only when required.
- Identity owns API key management, validation, storage and organization cleanup.
  Use a fresh Identity schema without importing previous credentials. Keep the HTTP
  routes and operation IDs, and update generated clients, module forms and tests.
- The [security policy](../../../SECURITY.md) covers only the current release of
  each component. The [license](../../../LICENSE) is MIT.
- Validate each role's name, description and instructions, guides and relative links,
  retained skill names and hashes, GitHub issue references, DocFX output and relevant
  automated tests. Check a read-only review and each specialist's remit before
  relying on automatic delegation. Record any unavailable client checks on #433.

### Documentation review before push

Provide one [shared review skill](../../../.agents/skills/docs-review/SKILL.md) and a
[local pre-push check](../../../scripts/docs-review.mjs) for Husky and the existing
Git hooks path. The skill is part of this repository. The dependency lock covers only
third-party skills. Require guide paths at the outgoing tip and an explanation of the
update or why the guides remain accurate. Verify branch creation, later pushes,
changed tips, unrelated worktree edits, multiple refs, tags and deletions using
disposable local repositories. Keep the rendered site checks in batch F.

## Original scope

The audit covered 232 Markdown files, 79 supporting files and 18 files with embedded guidance.
Each path has one primary workstream. A file can need corrections across several topics.
Coordinate edits to shared entry points in the same change where possible.

| Workstream | Update | Condense | Move | Archive | Remove | Keep | Total |
|---|---:|---:|---:|---:|---:|---:|---:|
| 01 · Recovery and operations | 12 | 2 | 0 | 0 | 0 | 9 | 23 |
| 02 · Identity and external integrations | 12 | 2 | 0 | 0 | 0 | 0 | 14 |
| 03 · Publication, licensing and support | 10 | 1 | 0 | 0 | 0 | 6 | 17 |
| 04 · Local setup and forks | 7 | 4 | 0 | 0 | 0 | 0 | 11 |
| 05 · Backend architecture | 16 | 7 | 0 | 0 | 0 | 7 | 30 |
| 06 · Frontend and packages | 13 | 6 | 0 | 0 | 0 | 13 | 32 |
| 07 · Tests and contribution rules | 10 | 6 | 0 | 0 | 0 | 5 | 21 |
| 08 · Agent prompts and issue intake | 4 | 8 | 0 | 0 | 0 | 7 | 19 |
| 09 · Shared skills | 15 | 1 | 49 | 0 | 9 | 30 | 104 |
| 10 · History and retrieval | 8 | 0 | 1 | 37 | 0 | 6 | 52 |
| 11 · DocFX and prevention | 4 | 0 | 0 | 0 | 0 | 2 | 6 |
| **Total** | 111 | 37 | 50 | 37 | 9 | 85 | 329 |

The per-file decisions, rationale and source lines live in the issue.

- [01–05 · Operations through backend](https://github.com/bc-solutions-coder/wallow/issues/433#issuecomment-8222676257)
- [06–07 and 10–11 · Frontend, checks, history and site](https://github.com/bc-solutions-coder/wallow/issues/433#issuecomment-8222677486)
- [08–09 · Prompts, rules, skills and metadata](https://github.com/bc-solutions-coder/wallow/issues/433#issuecomment-8222677909)

The original 85 keep recommendations anchor verification. The other 244 paths need a correction, consolidation,
relocation or a decision about their place in the working tree. Review whole skills as units.
A documentation mismatch alone does not justify changing application behavior.

## Delivery order

| Batch | Suggested reviewers | Depends on | Exit evidence |
|---|---|---|---|
| A · Historical cleanup and current stack | Docs, platform | Check references and preserve access first | Before/after search, resolved citations, rendered preview |
| B · Recovery and access guidance | Operations, Identity, SDK | Can run alongside A | Disposable recovery walkthrough and consumer tests |
| C · Setup and publication | Developer experience, release maintainers | Use the same stack references as A | Two clean starts, tag and workflow verification, owner decisions |
| D · Standards and agent review | Backend, frontend, tooling | Start the review fix immediately. Coordinate API policy with #430 | Paired rule and test examples, review fixtures, working issue intake |
| E · Consolidation and optional tools | Package owners, agent maintainers | Establish authoritative guides and callers in C and D | Clean install, link checks, source and skill inventories |
| F · Prevention and closeout | Docs, CI | Checks can start in A. Enforce after earlier fixes | Rendered site, regression checks, disposition of each finding |

Split batches into small pull requests by owner. The first change should remove misleading
historical lookup results. An unresolved support or licensing decision only holds its own text.

## A · Retire obsolete material first (10, parts of 01, 04 and 11)

1. Inspect the issue bodies and comments, repository links, tests, templates and scripts that
   reference each candidate. Keep active plans and any path an open issue depends on. For a
   completed report with useful evidence, keep a dated link to the exact Git revision.
   Remove unrelated dumps, stale dependency recommendations and one-off review utilities
   from the working tree. Do not replace version numbers inside historical evidence.
2. Preserve the two tracker records cited by [#97](https://github.com/bc-solutions-coder/wallow/issues/97)
   and provide an opt-in way to retrieve the full export. Preserve the [#190](https://github.com/bc-solutions-coder/wallow/issues/190)
   failure-model reference and the observability paths cited by #245 and #252–#254.
   Keep real changelogs and accepted decisions. Repair the missing research citation in ADR 0001.
3. Derive the SDK and runtime from `api/global.json`, `api/Directory.Build.props` and the service
   project or container definition. Align the README, migration guide, public homepage, and
   HTML and rendered social previews. Avoid scattering point releases throughout prose.
4. Retire the dated architecture scorecard after preserving its useful pattern guidance.
   Repoint its inbound links. Keep the past homepage review and old dashboard task list out
   of site content. Reconcile any unfinished work with its issue or PR before removal.
5. Reconcile the five active publishing records tied to closed [#283](https://github.com/bc-solutions-coder/wallow/issues/283)
   against the later scope decision. Record completion or supersession in place where
   applicable. Keep outstanding main-cache work with [#280](https://github.com/bc-solutions-coder/wallow/issues/280).

**Verify** that searching tracked text for the prior runtime and obsolete framework badges
finds no current guidance or retired working notes claiming that target. Inspect image text too.
Check representative old IDs against the original JSON. Verify that pinned evidence opens and
that every retained site page has a route through the TOC.

## B · Correct procedures people copy (01–02)

- **Operations.** Remove generic production migration shortcuts and broad destructive cleanup.
  Require an identified target, backup, schema and history comparison, restore procedure and
  scope-specific verification. Correct key rotation, Garage mismatch handling, example settings,
  managed versus external ingress and the difference between interpolation and valid secrets.
  Walk recovery on disposable infrastructure. Never use a live stack for this exercise.
- **Observability.** Explain how to select local LGTM versus independent query, ingestion and
  operator services. Separate request ID, API correlation ID, activity ID and exported trace ID.
  Keep the instrument section consumed by `CustomInstrumentExportTests` accessible. Leave live
  operator, capacity and package verification to #252, #253 and #254.
- **Identity and SDK.** Reconcile the public issuer, discovery origin, login proxy, BFF and
  resource-server roles. Update logout method, CSRF handling, cookie versus server sessions,
  refresh, callbacks, scopes and error examples. Keep OIDC isolation as a decision and describe
  actual validation and revocation dependencies. Confirm sensitive policy questions privately.

**Verify** a signed-in and absent-session logout, CSRF rejection, a least-privilege profile
request, and the relevant scope and error contracts. Use actual consumer scenarios. Refer any
implementation gap to the responsible team before promising the behavior.

## C · Give each workflow one owner (03–04)

- The developer guide owns the service matrix. Separate Aspire from manual Compose, including
  credentials, migrations, seeding, telemetry and port ownership. Let onboarding, the README,
  contributor guide and landing page link to that sequence. Test upstream-only and two-sided
  configuration edits in a disposable fork before describing what the merge driver preserves.
- The CI publication guide owns run selection, release triggers, retry, image tags and packages.
  Keep change semantics in versioning and rollout in deployment. Update SDK generation, package
  instructions, CI comments and fork examples together. Verify current workflow inputs without
  publishing. Run the validation, image, package and site helper tests.
- Get owner decisions on license and trademark text, component support lines and private
  reporting channels. Preserve third-party notices. A manifest version cannot establish support.

**Verify** both local modes from fresh checkouts, one current registration and SDK example,
and a documented mapping from the release catalog to each consumer guide.

## D · Resolve contradictions before enforcing rules (05, 07–09)

1. **Review scope.** Provide separate review modes for committed changes and pending work.
   Exercise staged, unstaged, intended untracked and mixed cases, plus a genuinely empty diff.
   Keep discovery scoped to the requested spec, applicable project rules and current tests.
2. **Architecture.** Align the three backend roles, glossary, module guide and local instructions
   with project references, the registry and architecture tests. Explain shared contracts,
   service calls, event discovery limits, read routing, enum conversions and controller exceptions.
   Use #400, #402, #420, #423 and #425 for implementation evidence. Coordinate conventions with
   [#430](https://github.com/bc-solutions-coder/wallow/issues/430) and link [#431](https://github.com/bc-solutions-coder/wallow/issues/431)
   for API rollout evidence.
3. **Contribution rules.** Align the local fast and integration tiers, CI filters, coverage
   artifacts, E2E selectors, reusable test helpers and source-reading exceptions. Resolve the
   competing Git hooks and decide which commit rules apply to automation. Label each rule
   as enforced, preferred or intentionally excepted and link the check where one exists.
4. **Agent instructions.** Keep the root router short. Limit assumptions about disposable
   state and remote writes to the intended task. Align GitHub issue forms with the registry.
   Distinguish category labels from triage state. Make approval requirements reachable from
   the tracker instructions, including clients that only read shared Markdown.

**Verify** the relevant architecture checks and representative lint and app tests. Run a
review fixture for each diff mode and test discovery with a category-only issue fixture.

## E · Consolidate guides and skills (06, 08–10)

- Package READMEs own public entry points and one example. Keep local editing constraints in
  the applicable shared guide. Use the SDK guide for shared environment settings and app docs for
  differences. Validate query and mutation exports, form failures, server module placement,
  navigation focus, component examples, Storybook and E2E selectors against live behavior.
- Check usage and dependencies before trimming the 39 skills. The proposal retains 17 shared,
  moves 18 to optional installation and withdraws four setup or course-specific bundles.
  Repair bootstrap fallback references in retained workflows first. Keep helpers and metadata
  with each skill, regenerate the lockfile, then verify names and cross-skill calls
  after a clean install. Keep a restoration path for any workflow still in use.
- Link historical IDs and resolved research to pinned evidence. Keep current instructions in
  one owner document. Keep generic vendor examples and dated work out of standards lookup.

**Verify** affected frontend changes with `pnpm check`, applicable browser journeys and packed
consumer checks. For affected backend behavior, use `./scripts/run-tests.sh all` with Docker.
Record skipped checks explicitly.

## F · Prevent recurrence and close (11)

Extend the existing documentation job to compare eligible Markdown with navigation and validate
rendered links, fragments and current workflow references. Account for generated API navigation,
GitHub links, historical links and intentionally excluded folders. Use the existing DocFX build
and rendered theme checks. Prefer behavior and output checks over assertions on prose.

Repeat the baseline search for prior framework targets, retired product names, branding paths
and obsolete workflow commands. Confirm old IDs and active issue paths still resolve. Post the
before/after results, relevant test runs, PRs, and any outstanding owner decisions to #433.
Close only when each workstream has evidence or an explicitly accepted exception. Mark this
plan completed or superseded in place.
