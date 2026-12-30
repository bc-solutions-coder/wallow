# Contributing to Wallow

Thank you for your interest in contributing to Wallow! This guide will help you get started.

## Getting Started

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) and Docker Compose
- [Node 24](https://nodejs.org/) (see `.nvmrc`) and pnpm 11.24.0 (see `packageManager` in
  `package.json`)
- A code editor (Visual Studio, Rider, or VS Code)

### Local Setup

1. Fork and clone the repository
2. Install workspace dependencies:
   ```bash
   pnpm install
   ```
3. Start infrastructure services:
   ```bash
   pnpm backend:infra
   ```
4. Run the backend (the Aspire AppHost orchestrates the API, both React apps, migrations, and the seeder):
   ```bash
   pnpm backend
   ```
5. Run the quality gates to verify your setup:
   ```bash
   ./scripts/run-tests.sh          # backend
   pnpm check                      # frontend
   ```

See the [Developer Guide](docs/getting-started/developer-guide.md) for detailed setup instructions and service URLs.

### Agent and repo conventions

Start with [the shared agent guide](AGENTS.md) and follow the linked guides for the
areas you change. Use the [issue tracker conventions](docs/agents/issue-tracker.md)
and [testing guide](docs/development/testing.md) in any client.

Codex reads project roles from [`.codex/agents/`](.codex/agents/). Ask it to use
`code-reviewer` for backend review, `csharp-developer` for implementation,
`enterprise-architect` for design, `docfx-specialist` for the site,
`dotnet-concurrency-specialist` for race analysis or `dotnet-benchmark-designer`
for measurement. For example, ask it to have `code-reviewer` inspect the pending
backend changes and report findings without editing files. The roles inherit
session permissions. Use a read-only session when you need enforced read-only access.
Other clients can use the same [task guides](.agents/skills/) and repository instructions.

## Documentation review before pushing

Review the outgoing changes against the guides people will use. Check affected commands,
defaults, examples and links. Commit corrections alongside the implementation. For a
behavior-preserving change, record why the current instructions still apply.

The normal `pnpm install` configures Husky through the workspace prepare script.
If your checkout uses the existing `.githooks` path, it runs the same check with Node 24.
Check the active path with `git config --get core.hooksPath`. If it is unset after
installing dependencies, run `pnpm exec husky` and verify it reports `.husky/_`
when you check again. Preserve any custom hook manager and chain the same pre-push
command with Git's arguments and standard input. Use the [review skill](.agents/skills/docs-review/SKILL.md) in any client.

1. Run `git push --dry-run` with the destination you intend to push to. The first attempt
   stops for an unreviewed implementation change. Read the printed diff and suggested
   guides. Search for the changed names in other relevant guides too.
2. After committing any fixes, repeat the dry run. Copy the full base and tip IDs from
   its output. Run **one** of the following from the repository root, replacing the IDs,
   explanation and paths with your own. List every guide you checked.

   ```sh
   node scripts/docs-review.mjs record BASE TIP updated "Documented the new setup command" CONTRIBUTING.md
   node scripts/docs-review.mjs record BASE TIP unchanged "Internal rename leaves the documented options unchanged" api/README.md
   ```

3. Retry the push. A new tip or destination base needs a new review. Each branch is
   checked independently. For a new branch, the hook uses the merge base with the
   remote default branch, falling back to main, master or the empty tree.

The record stays in the local Git directory. The hook checks committed guide paths and
requires a changed guide for `updated`. The reviewer verifies the facts. Markdown-only
updates outside skills, tags and branch deletions skip this check. Local hooks cannot
enforce reviews in clients that disable or bypass them. Test both hook entry points
with `node --test scripts/docs-review.test.mjs`.

## How to Contribute

### Reporting Bugs

- Search [existing issues](../../issues) to avoid duplicates
- Open a new issue using the **Bug Report** template
- Include steps to reproduce, expected vs actual behavior, and your environment details

### Suggesting Features

- Open a new issue using the **Feature Request** template
- Describe the problem you're solving and your proposed approach
- Be open to discussion about alternative solutions

### Submitting Code

1. **Fork** the repository and create a branch from `main`
2. **Write tests** for any new functionality or bug fixes
3. **Follow the architecture** - see [Architecture](#architecture) below
4. **Use Conventional Commits** for your commit messages (see [Commit Messages](#commit-messages))
5. **Open a Pull Request** using the PR template

## Architecture

Wallow is a modular monolith following Clean Architecture and DDD principles. Before contributing, understand these rules:

- **Modules:** Identity, Storage, Notifications, Inquiries, ApiKeys, Branding
- **Layer order:** Domain → Application → Infrastructure → Api
- Domain has no external dependencies; Application depends only on Domain
- Modules communicate via Wolverine in-memory events, never direct project references
- Cross-module contracts go in `Shared.Contracts` only
- Each module owns its own database schema
- EF Core is the only data-access technology: writes through the module's `TenantAwareDbContext`, reads `NoTracking` through `IReadDbContext<T>`

The frontend half is a pnpm workspace: `apps/wallow-web`, `apps/wallow-auth`, and `apps/minimal-app`
(the external relying-party example, built on the published SDK alone), built on the `packages/*` libraries. See
[app guidance](apps/AGENTS.md) and [Frontend Setup](docs/development/frontend-setup.md).

For adding new modules, see `docs/architecture/module-creation.md`.

## Commit Messages

All commits must follow [Conventional Commits](https://www.conventionalcommits.org/):

```
<type>[optional scope][!]: <description>
```

`feat` is a minor bump, `fix` a patch, and `!`/`BREAKING CHANGE:` a major; every other type is
non-releasing. The complete type table lives in
[Versioning](docs/operations/versioning.md) — it is the only copy, so read it there.

**Examples:**
```
feat(inquiries): add form validation
fix(identity): resolve null reference in tenant resolver
test(storage): add upload service unit tests
docs: update contributing guide
```

Add `!` after the type for breaking changes: `feat!: redesign authentication API`

## Code Style

- **C#:** use explicit types instead of `var` (this rule is C#-only; TypeScript uses inference
  normally). Check the [backend guide](api/AGENTS.md) and [editor settings](api/.editorconfig).
- **TypeScript:** the toolchain is oxc (`oxfmt` + `oxlint`), not prettier/eslint — `pnpm format`
  and `pnpm lint` are the entry points.
- Follow existing patterns within each module
- Keep domain logic free of infrastructure concerns
- Write unit tests for domain and application layers

## Pull Request Process

1. Ensure both quality gates pass: `./scripts/run-tests.sh all` (backend — `all`, not a bare run,
   because a bare run filters out every `Category=Integration` test) and `pnpm check` (frontend)
2. Update documentation if you changed public APIs or behavior
3. Fill out the PR template completely
4. Request review from a maintainer
5. Address any feedback promptly

## Questions?

If you have questions about contributing, open a [Discussion](../../discussions) or reach out at BC@bcordes.dev.

## License

By contributing to Wallow, you agree that your contributions will be licensed under the [Apache License 2.0](LICENSE).
