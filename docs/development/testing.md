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

## Apprise email smoke test

From the repository root, with Docker Compose v2, Bash and OpenSSL installed, run

```bash
./scripts/test-apprise.sh
```

The transport test starts only Apprise and a dedicated
`apprise-mailpit` sink from `docker/docker-compose.apprise.yml`. Each run gets a unique Compose
project, an internal network, no published ports and temporary credentials. The runner ignores
local environment files and removes the containers, volumes and network on exit. Leave the
Identity Mailpit and any existing development stack running.

The test checks Apprise API and core 2.5.0, then provisions one locked email route. It uses
the application login to send two marked messages to different synthetic addresses and inspects
Mailpit's raw SMTP messages for the exact envelope, headers and HTML. Rejected requests must
leave the mailbox unchanged. No provider account or Wallow API is required. This tests the
transport only.

To include Wallow's C# client and worker, install the SDK pinned in `api/global.json` and run

```bash
./scripts/test-apprise.sh --managed
```

The managed run builds the Notifications tests in Release mode, runs the transport checks
above and starts a disposable PostgreSQL database and a .NET test runner on the same private
network. It exercises EF migrations, concurrent submission and dispatch, tenant isolation,
recipient policy, recovery and replay after erasure. The test reads Mailpit independently.
The managed fixture also runs each Identity purpose against an isolated receipt
reader, restarts the worker and compares the independent messages. Shared method
tests exercise HTML, a Unicode title, exact file bytes at 10 MiB and rejection
above the limit. Uploads are enabled only for this test.
The full CI `integration-tests` job uses `--managed-no-build` with its verified Release
output. The normal fast suite covers worker and client decisions without a provider.

When upgrading Apprise, follow the [complete contract checklist](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/notifications/README.md#repeat-from-a-clean-checkout).
The private gateway, disposable stack and boundary test must use the same image
digest. Update the API and core checks together. Run the boundary test with its
isolated reports client, the PostgreSQL restore drill, all three channel contracts
and both application journeys. Keep real provider approval separate.

## Apprise SMS test

Run the isolated SMS fixture from the repository root with the pinned .NET SDK and Docker Compose.

```bash
./scripts/test-apprise-sms.sh
```

The runner builds the Notifications tests in Release mode. CI uses `--no-build` after
extracting that build. The Compose overlay provisions disposable PostgreSQL and the
pinned Apprise API and core on an internal network. A locked route uses synthetic
Twilio credentials. The test intercepts the final prepared provider request after
template expansion and number parsing, before any external connection.

The test compares the gateway request count with captured To, From and Body values.
It checks unsupported numbers, consent, opt-out, replay, daily quota, Unicode and
1,600-character bodies. A synthetic provider 429 surfaces as an ambiguous 424.
The worker must keep one uncertain receipt across restart. No real SMS is sent.
This fixture cannot establish carrier charges, SID availability or handset delivery.
Repeat it when changing the gateway image, SMS template or plugin.

## Managed push tests

Run the server contract and browser journey independently from the repository root.
Use the .NET SDK and Docker Compose for the server. Install the workspace packages
and Chromium for the browser.

```sh
./scripts/test-apprise-push.sh
pnpm --filter ./packages/testing exec playwright install --with-deps chromium
node --test packages/testing/scripts/browser-push/journey.mjs
```

The [server runner](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/test-apprise-push.sh) starts disposable PostgreSQL
and the pinned Apprise image on an internal network. One test exercises the database
migration, concurrent requests and workers, transfer, reactivation and late responses
with an HTTP probe. A second test uses the real Apprise adapters against isolated OAuth,
Firebase and Gorush captures. It checks the expanded requests and uncertain provider
failures. Neither test contacts a real provider. Pass `--no-build` only after a Release
build of `Wallow.Notifications.Tests`.

The [browser journey](browser-push.md) uses the SDK, a local BFF, a service worker and
Chromium with synthetic subscriptions. Allow more than 61 seconds for the closed-tab
offline test. Verify real device delivery and revocation separately before enabling
[managed push](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Notifications/README.md#managed-push-rollout).

## Notification upgrade and restore

From a trusted checkout, select two compatible Git commits with different
Notifications source. Set `COMPATIBLE_SHA` to the previous build and
`CANDIDATE_SHA` to the proposed release. Both are compiled and executed.
Use the pinned SDK, Git, Docker Compose, GnuPG and OpenSSL.

```sh
./scripts/test-notification-upgrade.sh "$COMPATIBLE_SHA" "$CANDIDATE_SHA"
```

The [rehearsal](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/notifications/README.md#exercise-two-compatible-builds)
runs eight isolated migration and worker processes against disposable PostgreSQL, Apprise and
Mailpit. It verifies exactly four independent managed email receipts across
rotation, rollback and an encrypted restore. It uses synthetic credentials.
A release still requires the actual host, key recovery and provider checks.

## Controlled ZeptoMail delivery

Run `python3 scripts/test-zeptomail.py offline` from the repository root with
Python 3.11+, OpenSSL, the pinned .NET SDK, BuildKit and Docker Compose
2.24.4 or later. No provider secrets are required. A disposable guest status
change passes through the private gateway and relay to Mailpit. The pilot
requires one matching receipt and an empty login mail server. CI uses
`offline --no-build` with its Release test output.

For the [isolated ZeptoMail pilot](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/zeptomail.md),
use `init` to create an ignored local secrets file and `check` to validate
it. Provider tests require explicit confirmation and matching Agent settings.
Verify the credential belongs to the intended Agent in Zoho. A live Agent
can deliver real mail even if the local label says sandbox. If a run fails,
check the reported inquiry ID in the Agent log before trying again. A new
run creates a new inquiry and can send another message.

## Inquiry status notification journey

Use Docker Compose v2.24 or newer with Bash, OpenSSL and the pinned .NET SDK.

```bash
./scripts/test-notification-journey.sh
```

The script builds the API tests in Release mode. CI uses `--no-build` with the verified
build output. The disposable override starts PostgreSQL, Valkey, the login Mailpit,
Apprise and a second Mailpit. Two internal networks
keep the API away from the Apprise SMTP sink. A temporary HTTPS probe records submissions
and exposes the sink's read-only message API. No host ports or live credentials are needed.

The fixture in `api/tests/Wallow.Api.Tests/Integration/NotificationJourney/` runs
Kestrel in Development with synthetic sign-in credentials and real tenant, scope,
authorization and Wolverine middleware. It checks HTTP writes, database transactions,
authenticated SSE frames, worker recovery across two processes and raw SMTP receipts.
The second process drops an accepted response and stops Apprise. The login sink must
stay empty. The command removes the stack and its volumes even when an assertion fails.

The inquiry test also checks submission, public and internal comments,
administrator routing, inbox permission checks, unread counts and archive.

## Identity notification journey

Run the same disposable infrastructure with real account services and anonymous
HTTP requests. Use a separate invocation so the inbox starts empty.

```bash
./scripts/test-notification-journey.sh --identity
```

CI uses `--identity-no-build`. The test reads links and codes from raw mail,
verifies the account, resets the password, signs in by magic link and OTP and
exchanges the tickets for cookies. The probe excludes credential-bearing POSTs
from its capture log. The tenant section uses the Identity services, including
an invitation from the inbox and organization and service account changes.
No external recipient or provider credentials are required.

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
