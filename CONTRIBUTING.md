# Contributing to Wallow

Thank you for your interest in contributing to Wallow! This guide will help you get started.

## Getting Started

Fork and clone the repository, then follow the
[developer guide](docs/getting-started/developer-guide.md#getting-started) to start
Wallow and verify your setup. See the [fork guide](docs/getting-started/fork-guide.md)
if you maintain a product fork.

Run `./scripts/run-tests.sh` for the fast backend suites and `pnpm check` for the
frontend. Choose additional checks from the [testing guide](docs/development/testing.md)
for the areas you changed.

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

### Local checks and hook selection

Git uses one `core.hooksPath` at a time. Both repository options run the documentation
review before pushing. Their pre-commit behavior differs.

- [Husky](.husky/pre-commit) runs [lint-staged](.lintstagedrc.mjs), which can edit
  staged files. Review the resulting diff.
- [The alternate Git hook](.githooks/pre-commit) checks formatting of staged C# paths.
  It does not run the frontend checks.

Neither option validates individual commit messages. CI checks the pull request title.
For documentation, run `python3 scripts/ci/docs_check.py` with PyYAML installed.
Follow [the site build instructions](docs/AGENTS.md) and run
`python3 scripts/ci/docs_check.py --site` to check rendered links.

## How to Contribute

### Reporting Bugs

- Report potential vulnerabilities privately using the [security policy](SECURITY.md).
- Search [existing issues](https://github.com/bc-solutions-coder/wallow/issues) to avoid duplicates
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

Start with the [architecture overview](docs/architecture/overview.md). Add each operation
as a vertical slice in its owning module. For writes, follow A-Frame Architecture by
keeping business decisions in domain code and coordinating persistence and messaging
in a handler or service. Use a public contract to cross a module boundary.

Follow the [module creation guide](docs/architecture/module-creation.md) for registration
and tests. Check the [architecture tests](api/tests/Wallow.Architecture.Tests/) and
[backend guidance](api/AGENTS.md) when changing boundaries.

For app and package changes, use [app guidance](apps/AGENTS.md),
[frontend setup](docs/development/frontend-setup.md) and the [package index](packages/README.md).

## Commit Messages

All commits must follow [Conventional Commits](https://www.conventionalcommits.org/):

```
<type>[optional scope][!]: <description>
```

Use the same format for your pull request title. See
[Versioning](docs/operations/versioning.md) for supported types, breaking changes and
release impact. For example, `fix(identity): reject expired invitations` describes
a bug fix.

## Code Style

- **C#:** use explicit types instead of `var` (this rule is C#-only; TypeScript uses inference
  normally). Check the [backend guide](api/AGENTS.md) and [editor settings](api/.editorconfig).
- **TypeScript:** the toolchain is oxc (`oxfmt` + `oxlint`), not prettier/eslint — `pnpm format`
  and `pnpm lint` are the entry points.
- Follow existing patterns within each module
- Keep domain logic free of infrastructure concerns
- Test domain rules in isolation and mirror the feature path for operation tests

## Pull Request Process

1. Run `./scripts/run-tests.sh all` for backend changes and `pnpm check` for changes
   affecting apps, packages or workspace tooling. Run both for changes spanning
   those areas. Use the [testing guide](docs/development/testing.md) to select
   additional checks such as cross-app journeys. Report skipped checks and why.
2. Update documentation for changed behavior and complete the pre-push review.
3. Fill out the PR template, including the commands run and their results.
4. Request maintainer review and resolve feedback. The
   [CI validation route](docs/operations/ci-publication.md#what-ci-validates)
   determines the required automated checks, which can exceed the local checks.

## Questions?

If you have questions about contributing, open a [Discussion](https://github.com/bc-solutions-coder/wallow/discussions) or reach out at BC@bcordes.dev.

## License

By contributing to Wallow, you agree that your contributions will be licensed under the [MIT License](LICENSE).
