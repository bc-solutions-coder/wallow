# Configure CI and publication

PRs validate without production credentials. Successful main CI runs supply the exact packages, images and documentation used by publishing. Application rollout is covered by the [deployment guide](deployment.md).

## Configure validation

1. Enable GitHub Actions for the repository.
2. Require the GitHub Actions `CI / required` check before merging to `main`.
3. Require branches to be up to date before merging.
4. Keep pull requests and squash merges required, without bypass permissions.

PR validation uses local Turbo outputs and optional GitHub caches. PR jobs request no production environment or Tailscale credentials.
Deleting a cache causes work to run again. Cache availability does not replace validation.

Forks default to the `portable` security profile. Set repository variable `SECURITY_PROFILE=codeql` only when CodeQL is available for that repository.
The portable profile still runs its declared security checks. Review retained scanner reports when a policy gate fails.

### What CI validates

[CI](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/ci.yml)
handles pull requests targeting `main`, pushes to `main`, a weekly schedule and manual
runs. The [change classifier](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/ci/validation.py)
selects the checks for the complete diff. Both sides of renames count.

- **Documentation route.** Every changed path must be one of the root files
  `README.md`, `CONTRIBUTING.md`, `CODE_OF_CONDUCT.md`, `SECURITY.md`, or a Markdown
  file or `docs/**/toc.yml` under `docs/`. Change classification, policy, DocFX and security
  checks still run.
- **Full route.** All other changes, including package READMEs, workflows and JS-only
  edits, run those checks plus the .NET build, unit, integration and cross-tenant
  tests, merged coverage, images, Playwright, JavaScript, OpenAPI and, for the
  `codeql` profile, CodeQL. Scheduled and manual runs, empty diffs and failed
  comparisons also take this route.

`CI / required` checks for the expected successes and skips. Policy includes
[PR title validation](versioning.md#commit-message-format). See
[testing](../development/testing.md#ci) for coverage and suite details.

### Validate a Dependabot pull request

[Dependabot](https://github.com/bc-solutions-coder/wallow/blob/main/.github/dependabot.yml)
groups weekly npm, NuGet and GitHub Actions version updates into one PR. Security
updates can arrive separately. Review those promptly.

For PRs authored by `dependabot[bot]`, the first attempt of each CI run checks
routing and policy only. It reports a separate Dependabot check and leaves
`CI / required` pending. This also applies after an edit, rebase or new push.

1. Review the updates and resolve any policy failures, including the PR title.
2. Open the **latest CI run** for the current PR revision. Select **Re-run all jobs**
   in GitHub Actions, or use `gh run rerun RUN_ID` with that run's numeric ID.
3. Wait for `CI / required` to pass on the current revision. Re-running only
   failed jobs may reuse the deferred classification. Always re-run all jobs.

The new attempt validates the complete diff using the normal routes above.
Human-authored PRs, main pushes, scheduled runs and manual dispatches keep
their usual validation. A dispatch on main does not validate a PR.

## Configure main Turbo caching

1. Create the `production` environment.
2. Restrict its deployment branches to the exact `main` branch, without tag or wildcard rules.
3. Add the following environment secrets.

| Secret                             | Purpose                                                           |
| ---------------------------------- | ----------------------------------------------------------------- |
| `TURBO_API`                        | Complete private cache URL, including the correct scheme and port |
| `TURBO_TEAM`                       | Cache namespace                                                   |
| `TURBO_TOKEN`                      | Cache bearer credential used by CI                                |
| `TURBO_REMOTE_CACHE_SIGNATURE_KEY` | Independent client key for signed cache artifacts                 |
| `TS_OAUTH_CLIENT_ID`               | Tailscale OAuth client ID                                         |
| `TS_OAUTH_SECRET`                  | Tailscale OAuth client secret                                     |

4. Configure the OAuth client to allow the runner's `tag:ci` identity to reach the cache.
5. For a fork, set repository variable `ENABLE_MAIN_CACHE=true`.
6. Merge a validated change and inspect the main JS job's cache diagnostics.

The upstream repository selects main caching automatically. Forks must opt in.
The job reports remote hits, local hits, and misses separately. Restored GitHub outputs can produce local hits even when the remote cache is available.
If the private cache is unavailable or its configuration is incomplete, validation falls back to local execution.

Keep these secrets in `production`. Adding an environment does not make its secrets available to every job.
Only jobs that request that environment receive its secrets. Only the cache-enabled main-push JS job requests `production`. Other full runs use the local JS job.
Local development can continue using local Turbo without the CI token.

## Configure publication destinations

Enable each repository variable with the literal value `true` after configuring its destination.

| Variable                    | Main-only environment and access                                     |
| --------------------------- | -------------------------------------------------------------------- |
| `ENABLE_RELEASE_AUTOMATION` | `production`, with `RELEASE_PLEASE_TOKEN`                            |
| `ENABLE_PACKAGE_PUBLISH`    | `package-publish`, with repository Actions access to GitHub Packages |
| `ENABLE_IMAGE_PUBLISH`      | `image-publish`, with repository Actions access to GHCR              |
| `ENABLE_DOCS_DEPLOY`        | `github-pages`, with Pages configured for GitHub Actions             |

Package and image writers use job-scoped GitHub tokens. Pages uses its job token and OIDC. They do not need copies of production secrets or a repository `NODE_AUTH_TOKEN`.

### From CI to publication

1. [Publish](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/publish.yml)
   runs after successful push CI on `main` in this repository, or by manual dispatch on
   `main`. Authorizing a run requires its exact attempt, successful required check and
   matching artifact identities. The preparation job verifies digests and archives.
   Documentation-only builds supply the site and documentation image. Full builds also
   supply the application and infrastructure images and packed libraries.
2. When enabled and the validated commit is still current `main`, the reusable
   [Release Please workflow](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/release-please.yml)
   reconciles release PRs and releases. Release PRs pass through normal validation.
   Review [component versions and tags](versioning.md#version-flow) before merging.
3. The enabled publishers select releases pointing to the validated commit.
   [Publish released version](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/release-publish.yml)
   also handles a published GitHub Release by locating successful push CI for its commit
   and dispatching Publish. This covers releases whose commit has since left the tip
   of `main`. Neither a PR build nor a manually started CI build qualifies as a producer.

## Package and image tags

The [publication catalog](https://github.com/bc-solutions-coder/wallow/blob/main/.github/ci/publication.json) lists components and destinations. Packages publish only when their release tag matches the validated commit and packed version. Internal dependencies must exist before dependent packages publish. Registry checks reject conflicting immutable bytes.

Stable packages advance `latest`, `major-X` and `minor-X.Y`, in addition to retaining a content-derived staging tag. Images use immutable `sha-<full-commit>` tags with all 40 hexadecimal digits. A current main build can advance `nightly`. Platform releases also publish immutable version tags and stable `latest`, `X` and `X.Y` tags. Prereleases receive immutable versions without stable aliases.

Newer stable releases prevent older retries from moving stable tags backward. An older main build cannot advance `nightly` or deploy Pages. Existing mutable legacy tags can advance without a historical receipt migration. Conflicting immutable versions are never overwritten: investigate the conflict and publish a new version for changed content.

## Documentation deployment

Read-only preparation validates and repackages the exact CI site archive. The Pages job uses [actions/deploy-pages](https://github.com/actions/deploy-pages) to deploy that artifact, skipping it if the source is no longer current main. The workflow and Pages environment show deployment status.

## Retry publishing

Open **Actions → Publish → Run workflow** on `main`. Copy `run_id` and `run_attempt`
from the successful **CI** push run that produced the artifacts. For a single release,
supply its numeric GitHub `release_id` as well. Its tag must resolve to the same
commit. Check the producer's artifact list and the destination flags above first.

A retry checks the registry, reuses identical immutable outputs and publishes missing outputs. Publishing is serialized. Separate outputs are not one transaction; after a partial failure, inspect the failed job and rerun the same validated inputs.

Logs and result artifacts provide diagnostics. Publication does not depend on custom receipts attached to Releases; existing receipt assets can remain as historical records.

Publication inputs are retained for 30 days. After expiry, the workflow cannot retry those original bytes. Validate a new main commit and publish a new release version as needed. Historical build reconstruction is outside this pipeline.

## Fork configuration

Before enabling package publication in a fork, update the package scope in the catalog, workspace manifests, Release Please configuration and lockfile. Publishable manifests must use `repository.type: git`, `repository.url: https://github.com/OWNER/REPOSITORY.git`, and `https://npm.pkg.github.com` as their registry. Preserve the catalog component IDs and package basenames. Grant Actions access to existing destination packages and configure the main-only environments.

Forks may leave publishing disabled while using PR validation. Main remote caching is separately enabled with `ENABLE_MAIN_CACHE=true` and the production secrets listed above.

## Telemetry release evidence

Full CI uses the existing required jobs. The JS job exercises both built servers, serial browser suites and the same packed candidate used by the export and fork checks. The unit job runs the .NET contracts, freshness tests, dashboard queries and the bundled release matrix. The Linux E2E job checks installation and same-tag mode changes with the validated images. A skipped registered inquiry test needs its own seeded verification. See [observability validation](observability-validation.md).

Before promoting a telemetry release, record the commit, candidate digest, Node and SDK versions, workload, service names, sanitized queries, sample trace ID, delivered counts, losses and outstanding limits. Link the successful CI run and the latest disposable **Observability proofs** runs. Verify default and filtered dashboards, the disabled baseline and at least one fresh read after each outage. Record live peer mappings, identity-provider access, disk quotas and aged retention separately. An unmeasured result stays unknown.

The telemetry component has independent tags such as `telemetry-v0.2.0`. Publication remains in the existing release workflow. Only after a matching release exists, use **Actions → Observability proofs → Run workflow** with its exact numeric version, or run the command below with read access to the package in GitHub Packages. Configure npm authentication outside the repository. Do not set `CI_PACKAGE_DIR` for a registry check.

```sh
./scripts/check-telemetry-artifact.sh --version 0.2.0
```

This example does not establish registry availability. The manual check downloads that exact release. A missing version, access failure or mismatched manifest fails the check. For [issue 254](https://github.com/bc-solutions-coder/wallow/issues/254) also repeat both registered consumer commands with the same `--version` on a disposable project and record the registry result separately. The scheduled and PR jobs use the local candidate without package-read credentials.
