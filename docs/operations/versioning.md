# Versioning guide

Use [Conventional Commits](https://www.conventionalcommits.org/) for commits and pull
request titles. Release Please reads the history on `main`. When squashing, check that
the final message describes the change and any compatibility impact.

## Commit message format

```text
<type>[(scope)][!]: <description>
```

The CI policy checks the **pull request title**. It requires a lowercase type, an
optional scope containing letters, digits, underscores, dots, slashes or hyphens, an
optional `!`, and a colon followed by a space and a description. The repository's
local hooks do not enforce individual commit messages. See the
[title check](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/ci/security.py).

### Types and version impact

| Intent | Example | Release guidance |
| --- | --- | --- |
| New functionality | `feat(inquiries): add draft submission` | Minor change |
| Bug fix | `fix(identity): reject expired invitations` | Patch change |
| Breaking change | `feat(sdk)!: remove the deprecated export` | Signal a major change and explain the migration |
| Other accepted types | `build`, `chore`, `ci`, `docs`, `perf`, `refactor`, `revert`, `style`, `test` | Choose the type that describes the work. Check the resulting release proposal for version impact. |

A commit may also describe an incompatible change in a footer separated from the
body by a blank line.

```text
fix(sdk): require an explicit callback origin

BREAKING CHANGE: Configure the callback origin before creating the server.
```

## Version flow

The [Release Please configuration](https://github.com/bc-solutions-coder/wallow/blob/main/release-please-config.json)
maps changed paths to components. The scope in a commit title helps readers.
It cannot select a component by itself. One change can affect several components.

| Component | Path | Version file updated by a release change | Git tag |
| --- | --- | --- | --- |
| Platform | `.` | `api/Directory.Build.props` | `vX.Y.Z` |
| API errors | `packages/api-errors` | `packages/api-errors/package.json` | `api-errors-vX.Y.Z` |
| SDK | `packages/sdk` | `packages/sdk/package.json` | `sdk-vX.Y.Z` |
| Telemetry | `packages/telemetry` | `packages/telemetry/package.json` | `telemetry-vX.Y.Z` |

Review the release PR's component versions, changelogs, dependency ranges and
[manifest](https://github.com/bc-solutions-coder/wallow/blob/main/.release-please-manifest.json)
together. A changed dependency may require a change in the consuming package as well.
The version recorded in Git can precede registry publication. For security support,
consult the [support policy](https://github.com/bc-solutions-coder/wallow/blob/main/SECURITY.md).

## A published package releases in two stages

Release Please reconciles release changes, Git tags and GitHub Releases when enabled.
The Publish workflow verifies the corresponding successful main CI run and exact
attempt, then publishes eligible artifacts to enabled destinations. Check the package
in the registry before telling consumers to upgrade.

Use [CI and publication](ci-publication.md) for workflow triggers, permissions,
[package and image tags](ci-publication.md#package-and-image-tags) and
[retries](ci-publication.md#retry-publishing). Editing the manifest or pushing a tag
alone cannot publish an artifact.
