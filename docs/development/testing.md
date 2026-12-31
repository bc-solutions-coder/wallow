# Testing Wallow

Run commands from the repository root after [developer setup](../getting-started/developer-guide.md#getting-started).
Restore the solution with `dotnet restore api/Wallow.slnx` before backend tests. The
[runner](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/run-tests.sh)
uses `--no-restore`. Frontend tests need the installed workspace and Playwright Chromium.

## Test tiers

| Command | Scope | Infrastructure |
| --- | --- | --- |
| `./scripts/run-tests.sh` | Fast .NET suites, excluding `Category=Integration` and `Category=E2E` | Local SDK |
| `./scripts/run-tests.sh integration` | All .NET tests marked `Category=Integration` | Docker |
| `./scripts/run-tests.sh all` | Entire .NET solution without a category filter | Docker |
| `./scripts/run-tests.sh arch` | Architecture tests | Local SDK |
| `pnpm test` | Workspace test scripts via Turbo | Node and Chromium |
| `pnpm check` | Workspace formatting, lint, generated files, builds, type checks, tests and consumer checks | Node and Chromium |
| `./scripts/e2e.sh` | Playwright journeys across running services | Docker, .NET SDK, Node and the selected browser |

The backend `all` run covers .NET tests. Run Playwright separately for browser journeys.
Use the [contribution checklist](https://github.com/bc-solutions-coder/wallow/blob/main/CONTRIBUTING.md#pull-request-process)
to choose checks for a PR. Record the actual scope, failures and anything skipped.

## Backend tests

Use the runner so all projects get the same settings and TRX summary. A bare run
excludes the Wolverine handler compilation checks and the Testcontainers suites.
Read the scope alongside the totals. A failed test command or zero tests across
the selected run fails the script. A per-project count of zero can be legitimate
when filtering the whole solution by category.

### Module shorthands

Use `identity` (including API keys), `storage`, `notifications`, `inquiries` or
`branding` to select one module test project. Other selectors are `api`, `arch`
(or `architecture`), `seeder`, `migrations`, `shared` and `kernel`. You can also
supply an existing project path. An unknown shorthand or tier is an error.

The optional second argument selects `integration` or `all` inside that project.
The Identity integration project is separate from the `identity` shorthand.

```bash
./scripts/run-tests.sh identity
./scripts/run-tests.sh api integration
./scripts/run-tests.sh api/tests/Modules/Identity/Wallow.Identity.IntegrationTests integration
./scripts/run-tests.sh storage all
```

### What to assert

Choose a behavior that would fail if the change regressed. Exercise a real handler,
endpoint, component or serialized output. Assert the observable result and relevant
side effects. In particular:

- Test both sides of a meaningful boundary, as in the
  [inquiry length tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/Features/SubmitInquiry/SubmitInquiryBoundaryTests.cs).
- For handlers, use a substitute to observe a dependency the handler calls. Calling
  the substitute directly only verifies its setup.
- Check the failure path, including cancellation, missing permissions or invalid input,
  when it has a different outcome. Keep checks of public API shape, field names or
  accessible names when changing them would affect consumers.
- Before deleting an overlapping test, identify the remaining assertion for the
  same behavior. A method's existence alone cannot prove routing or authorization.

These are review criteria. [PR 437](https://github.com/bc-solutions-coder/wallow/pull/437)
shows how overlapping tests were assessed and which checks were retained.

## Integration tests

Use the existing fixture for the subsystem. The shared
[WallowApiFactory](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Tests.Common/Factories/WallowApiFactory.cs)
runs the API through `WebApplicationFactory` and configures a test authentication
handler. A test that uses the handler can exercise authorization without proving a
real OIDC exchange. Use the [cross-app journeys](testing-e2e.md) for sign-in,
consent, logout and service-account tokens against the running identity server.
See [shared test helpers](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Tests.Common/README.md)
for fixture lifecycle and test identities. Use disposable data.

## Architecture tests

[ModuleBoundaryTests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/ModuleBoundaryTests.cs)
checks namespace boundaries and type conventions inside each module runtime.
A handler can query its own EF context. Domain types stay independent of EF and
Wolverine, and API types cannot depend on the module’s infrastructure namespace. Check the
[module guide](../architecture/module-creation.md) for project registration and
review conventions. [ModuleRegistryTests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/Modules/ModuleRegistryTests.cs)
checks the shared registration contract for every registered module. Put module-specific
behavior in the corresponding suite.

[FeatureStructureTests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/Modules/FeatureStructureTests.cs)
checks action placement, test coverage and handler uniqueness. Mirror the feature
path under `Wallow.{Module}.Tests/Features/`. Shared scenarios can identify an
existing test method in `api/tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json`.
Use the [Identity examples](../architecture/module-creation.md#identity-examples)
to trace an action to its tests. Verify both successful and refused requests.
The layout check alone cannot establish what the assertions prove.

## Frontend tests

Run the relevant package or app test script while developing. For example:

```bash
pnpm --filter ./apps/wallow-auth test
pnpm --filter ./packages/ui test
pnpm --filter ./packages/lint test
```

For a single file or project, pass Vitest arguments after the package's
`test` script. This keeps each package's configuration loader and setup files.

```bash
pnpm --filter ./packages/navigation test app-shell.mobile.test.tsx
pnpm --filter ./packages/ui test --project storybook
pnpm --filter ./apps/wallow-auth test --project node
```

Web and Auth use the [shared testing preset](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/README.md).
The minimal app is covered by Web's external-origin journey.

| Project | Default files | What it exercises |
| --- | --- | --- |
| Node | `*.test.ts` and `*.ssr.test.tsx` | Logic, server rendering, loader behavior |
| Browser | Other `*.test.tsx` files | DOM behavior in headless Chromium |
| Storybook in UI | `*.stories.tsx` | Rendering, interaction and the real themed stylesheet |

Projects may configure their own file lists. Use real browser controls and check
what a person can see, focus or activate. For CSS measurements, load the theme plugin
and local Tailwind entry in the browser setup. The UI package's ordinary browser
project has no stylesheet. See [component tests](component-library.md#how-it-is-tested).

Keep reusable Vitest helpers in `packages/testing`. Playwright-specific helpers such
as Auth's Mailpit client and Web's sign-in flow live beside their suites.
`pnpm lint:tests` checks `*.test.*` and `*.stories.tsx`. Playwright's `*.spec.ts`
runs through `pnpm lint`.

Prefer importing resolved configuration and checking behavior to matching source
text. The [lint rule](https://github.com/bc-solutions-coder/wallow/blob/main/packages/lint/src/rules/no-source-tests.ts)
checks direct filesystem imports in test files. The
[root config](https://github.com/bc-solutions-coder/wallow/blob/main/.oxlintrc.json)
has named exceptions for tool output, artifacts and export identity. The existing
[stylesheet helper](https://github.com/bc-solutions-coder/wallow/blob/main/packages/testing/src/browser-styles-wiring.ts)
still reads configuration and CSS from disk outside those test files. Pair this
limited wiring check with browser assertions of layout, color or interaction.
Lint cannot establish that every helper tests behavior.

## Code coverage

The runner supplies
[coverage settings](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/coverage.runsettings)
and removes its temporary results at exit. To inspect retained results, open
`coverage-report-<run-id>-<attempt>` from a full CI run. The merged artifact contains
Cobertura and an HTML summary and is retained for seven days.

The settings exclude generated code, including EF migrations, generated loggers
and `**/obj/**/opentelemetry/proto/**/*.cs` from the Protobuf compiler. The
handwritten OTLP exporter and gateway remain in scope.

Full CI explicitly collects .NET coverage in the unit and integration jobs. The
merge job requires both inputs. The
[coverage gate](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/ci/coverage_gate.py)
checks the unrounded aggregate line rate and fails below **90%** or on missing or
invalid aggregate data. This threshold applies to the merged backend report.
The separate cross-tenant job and browser tests do not add coverage to it.

## Docker test stack

Run [the E2E runner](testing-e2e.md#one-command-backend-dependent-runner) on a
disposable Docker host. It prepares the application images, migrates and seeds
fresh data, starts Web and the external example, and runs Auth locally or in a
container. Auth's first-run project creates the initial administrator. The runner
then reconciles memberships before the Web journeys. Use its printed ports.

## CI

See [CI validation](../operations/ci-publication.md#what-ci-validates) for events,
path selection and the `CI / required` check. On a full run:

- The backend jobs run Release builds, unit and integration tests, and a separate
  `Category=CrossTenant` selection. A fast local run cannot substitute for all three.
- The [JS workflow](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/js.yml)
  includes Vitest, route-tree drift, package artifacts, external consumption and
  the fork smoke check. The smoke check installs tarballs outside the workspace
  and typechecks [browser and server imports](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/fork-smoke/src/sdk-types.ts)
  against the packed SDK declarations. The OpenAPI job checks the API's build-time document.
- The E2E job runs Chromium against images built for the same revision.
  Inspect the job output and the `playwright-report-wallow-auth` and
  `playwright-report-wallow-web` artifacts. Artifact names include the run ID and
  attempt number. Reports are retained for seven days.
- Policy and DocFX checks run even on the documentation route. With PyYAML installed,
  run `python3 scripts/ci/docs_check.py` for current guides. Build the site with
  `./scripts/docs-serve.sh --build-only` after restoring the local tools. Run
  `python3 scripts/ci/docs_check.py --site` for rendered links and
  `pnpm --filter @bc-solutions-coder/testing test:docfx` for browser checks.
