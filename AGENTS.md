# Working in Wallow

Wallow is a fork-first .NET API and TypeScript workspace. Start with the
[developer guide](docs/getting-started/developer-guide.md) for setup and
[CONTRIBUTING.md](CONTRIBUTING.md) for the contribution workflow.

## Choose the relevant instructions

Read each applicable guide before editing. Some clients only discover instructions
above the directory where the session starts.

- [API](api/AGENTS.md) covers module boundaries, persistence and backend checks.
- [Apps](apps/AGENTS.md) covers routes, authentication and browser journeys.
- [Packages](packages/AGENTS.md) covers exports, lint, component and SDK tests.
- [Docker](docker/AGENTS.md) covers Compose inputs, secrets and environments.
- [Docs](docs/AGENTS.md) covers DocFX, navigation and plan retention.

Use [the SDK pin](api/global.json), [target framework](api/Directory.Build.props),
[registry](api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs), [Node pin](.nvmrc)
and [workspace scripts](package.json) for current facts. Plans, release notes and
[retired tickets](docs/agents/beads-archive/README.md) describe earlier revisions.

## Changes and verification

- Work from the repository root unless a command specifies another directory.
  Check the worktree before editing. Preserve unrelated changes. Confirm before
  deleting anything outside this project. Use disposable infrastructure for tests.
- Run the checks for the affected areas. Use `pnpm check` for the frontend and
  `./scripts/run-tests.sh` for fast backend tests. Integration tests require Docker.
  Report the commands run, failures and any checks skipped.
- Use [Conventional Commits](docs/operations/versioning.md) when committing. Share
  work, change issue state and publish artifacts only within the requested scope.
- Push immediately after every commit, including commits on backup branches.
  Verify that the remote branch points to the commit. Leave no commits unpushed.
  If the intended branch cannot accept the commit, use a separate backup branch
  on the same authorized remote and report the blocker. Preserve push checks.

## Before pushing

Use the [documentation review skill](.agents/skills/docs-review/SKILL.md) for implementation
changes. Check the guides for each affected area against the actual diff, update stale claims
and verify changed examples. Follow the [pre-push procedure](CONTRIBUTING.md#documentation-review-before-pushing)
for the exact commits being sent. Include the reviewed paths and outcome in your summary.
Perform the same review in clients without Git hooks.

## Agent workflows

[Issue tracking](docs/agents/issue-tracker.md), [triage labels](docs/agents/triage-labels.md)
and [domain terminology](docs/agents/domain.md) apply across clients. Wayfinder maps
are planning work. Follow the human approval rule in the tracker guide before implementation.

Use [$wallow-navigate](.agents/skills/wallow-navigate/SKILL.md) to trace TypeScript
calls to C# actions, find Wolverine handlers and check injected services. Its HTTP
and message lookups work offline. [Codebase Memory](docs/agents/codebase-memory.md)
is optional for local graph queries.

See [shared skills](.agents/skills/) and [optional tools](docs/agents/skills.md). Codex also discovers
[project agents](.codex/agents/). Other tools can follow the same scoped guides directly.
When working as a team, assign distinct areas, reconcile findings against the code and
release each teammate after the last handoff where the client supports it.
