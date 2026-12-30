# E2E Testing Guide

End-to-end tests drive Chromium, Firefox or WebKit via Playwright (`@playwright/test`) against
a running app. They live with the React apps in the pnpm workspace, not in the .NET solution.

> **Not the same thing as the component tests.** Vitest browser mode also drives a real
> Chromium, but it mounts a single component in an iframe with no dev server and no backend —
> that is a component test, covered in the [Testing Guide](testing.md). Playwright `e2e/` suites
> exercise the full app through a running dev or production server, and (for backend specs) the
> live API.

## Prerequisites

- Node 24 and pnpm (see the repo root `.nvmrc` and `packageManager`)
- Workspace dependencies installed: `pnpm install`
- Playwright browsers:
  `pnpm --filter ./apps/wallow-auth exec playwright install --with-deps chromium firefox webkit`

## Suite Layout

### `apps/wallow-auth/e2e/` — the reference pattern

The Auth suite includes the following checks.

| Spec                      | Backend dependency                                                         |
| ------------------------- | -------------------------------------------------------------------------- |
| `routes.spec.ts`          | None — the route-reachability gate                                         |
| `first-run-setup.spec.ts` | API — creates the first admin when needed, checks setup is closed and signs in |
| `failure-copy.spec.ts`    | API + Mailpit, covering lockout and throttling                                      |
| `login.spec.ts`           | API + seeded admin                                                         |
| `signup.spec.ts`          | API                                                                        |
| `logout.spec.ts`          | API (validates the post-logout redirect URI against the client allow-list) |
| `forgot-password.spec.ts` | API                                                                        |
| `reset-password.spec.ts`  | API + Mailpit                                                              |
| `magic-link.spec.ts`      | API + Mailpit                                                              |
| `otp-login.spec.ts`       | API + Mailpit                                                              |
| `mfa.spec.ts`             | API + Mailpit                                                              |

The config splits the run into two Playwright projects: `first-run` holds only
`first-run-setup.spec.ts`, and `main` (everything else) declares `dependencies: ["first-run"]`.
The disposable stack must start without an admin so the test can create `admin@wallow.dev`.
Both fresh and provisioned stacks must redirect subsequent visits to `/setup` to `/login`
and accept the administrator’s credentials. A failed setup probe fails the run.

Helpers: `register.ts` (signup fixtures), `mailpit.ts` (reads emails back over Mailpit's HTTP API), `totp.ts` (generates TOTP
codes for the MFA lifecycle), and `global-setup.ts` (wired in as Playwright's `globalSetup`).
Global setup warms each of the six routes in its `WARMUP_PATHS` list (`/`, `/login`,
`/register`, `/setup`, `/forgot-password`, `/reset-password`) to hydration so no spec's
readiness wait races Vite's cold pre-bundle, and — when `WALLOW_API_INTERNAL_URL` is set —
asserts the app proxies to the expected API by comparing the OIDC discovery issuer served
through the app against the one the API URL serves directly, which catches an orphaned dev
server left over from an earlier run being adopted by `reuseExistingServer`.

`routes.spec.ts` is the render-only deletion gate: it visits every route the app claims to
serve, asserts the response status is below 400, and waits for hydration. It proves each screen
is reachable, not that its flow is correct, so it needs only the app itself.

Everything else is backend-dependent and says so in a header comment. Those specs assert
**app-level signals** (`login-signed-in`, `verify-email-heading`, `register-error`) rather than
incidental side effects like a URL change — a bare `/login` visit carries no OIDC `returnUrl`,
so a successful sign-in renders the authenticated state in place instead of navigating.

### `apps/wallow-web/e2e/`

`routes.spec.ts` checks hydration at `/` and `/bff-demo`. `public-navigation.spec.ts` checks
the landing page header at seven viewport sizes. Dashboard journeys need a running API.

### `apps/wallow-web/e2e-cross-app/` — the cross-app journey suite

The five specs share `playwright.cross-app.config.ts` and require an external stack.

- **`registration.spec.ts`** covers domain selection and application and service account creation.
- **`service-account.spec.ts`** checks client credentials against the API.
- **`failure-surfaces.spec.ts`** checks dashboard error handling.
- **`login-journey.spec.ts`** exercises the complete wallow-web → wallow-auth → wallow-web login
  round trip. It needs three cooperating origins that only a full stack cross-wires: wallow-web
  (where the journey starts and ends), the API OIDC issuer, and wallow-auth (the login UI the
  API's `AuthUrl` redirects to).
- **`external-origin-login.spec.ts`** runs the same round trip from the `bff-example` origin,
  whose host port defaults to `:3003`, which authenticates as the seeded third-party `bff-example-client`
  client instead of `wallow-web-client`. Because that client is not seeded first-party, the API
  routes it through wallow-auth's interactive **consent** screen — the leg `login-journey.spec.ts` never
  reaches. `bff-example` exists only in `docker/docker-compose.test.yml`, so this spec needs the
  containerised stack specifically; Aspire has no equivalent service.

For the complete suite, use the [disposable runner](#one-command-backend-dependent-runner).
For just the login journey, start [Wallow locally](../getting-started/developer-guide.md#getting-started)
with the default development seed. In a separate terminal, run the following.

```bash
pnpm --filter ./apps/wallow-web test:e2e:cross-app login-journey.spec.ts
```

If you already have a disposable test stack, point `E2E_BASE_URL` at its Web origin
when running `test:e2e:cross-app`. The runner supplies this value automatically.

## Running

```bash
pnpm --filter ./apps/wallow-auth test:e2e     # needs a disposable test backend and Mailpit
pnpm --filter ./apps/wallow-web test:e2e      # wallow-web suite (port 3000)

# A single spec, or filter by title
pnpm --filter ./apps/wallow-auth exec playwright test routes.spec.ts --no-deps
pnpm --filter ./apps/wallow-auth exec playwright test -g "password login"
```

Playwright's `webServer` starts or reuses the app for the reachability gate.
For Auth's independent route checks, `--no-deps` skips the first-run project.
Use the runner below for tests that create the first administrator.

### One-command backend-dependent runner

Use [the runner](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/e2e.sh)
on disposable infrastructure. It removes this Compose project's volumes at startup
and teardown. It also sweeps inactive projects named `wallow-test` or starting with
`wallow-test-`. Keep persistent data outside these projects. Use distinct stack IDs
and host ports for concurrent runs.

The runner prepares infrastructure, migrations, the seeder, API, Web and the
minimal example. It waits for OIDC discovery, then runs the suites in order.

1. `pnpm --filter ./apps/wallow-auth test:e2e`
2. `pnpm --filter ./apps/wallow-web test:e2e` — the reachability gate
3. `pnpm --filter ./apps/wallow-web test:e2e:cross-app` — signed-in dashboard journeys,
   organization domain selection, application and service account registration, failure states,
   client credentials, external consent and logout

```bash
./scripts/e2e.sh                            # local run: (re)build images, up, test, down
E2E_SKIP_IMAGE_BUILD=1 ./scripts/e2e.sh     # reuse already-built :test images
# Run all three suites in each browser with separate fresh databases.
E2E_UP_SERVICE=wallow-auth E2E_BROWSER=firefox ./scripts/e2e.sh
E2E_UP_SERVICE=wallow-auth E2E_BROWSER=webkit ./scripts/e2e.sh
```

The runner starts with `E2E_SEED_ADMIN_EMAIL` empty. Auth's first-run project
creates the administrator. A second seeder pass reconciles seeded memberships
before the Web suites run. Use the runner's printed addresses for each run.

| Setting | Effect |
| --- | --- |
| `E2E_BROWSER` | Defaults to Chromium. Also accepts `firefox` and `webkit`. |
| `E2E_STACK_ID`, `E2E_*_PORT` | Override the generated project suffix or host ports. |
| `E2E_IMAGE_TAG` | Override the per-run tag or the reuse default `test`. |
| `E2E_SKIP_IMAGE_BUILD=1` | Reuse images only when they match this checkout. CI builds them first. |
| `E2E_UP_SERVICE=wallow-auth` | Run Auth in a container as CI does. Otherwise the runner normally uses a local Auth dev server. |
| `E2E_BASE_URL` | Target an existing Auth app when invoking the runner. It supplies Web's container URL separately for the Web suites. |
| `E2E_KEEP_STACK=1` | Leave the stack running for inspection and print its teardown command. |

### Registration and organization test data

The runner sets `E2E_DISPOSABLE_STACK=1` for its cross-app suite. The registration tests
then save an application and a service account through the BFF, close the one-time secret
view and check the persisted records on reload. They never print the returned credentials.
Running the spec directly leaves the final registration request mocked by default. Keep
this flag unset on any shared or long-lived instance.

The organization journey creates another membership. The admin UI tests select the
seeded Wallow membership when needed, so a second run can use the same isolated stack.
The 401 recovery test checks that a new session retains the previously selected organization.
On disposable stacks only, the external-origin test uses a separate session to withdraw
the test user’s existing grant for `bff-example-client` before exercising consent. It
reinstates that example client after checking suspension.

### Building behind a private proxy

The Node images use Dockerfile 1.20 or later for `COPY --parents`. Use an up-to-date
BuildKit builder. The apps share the workspace install, and each runtime image receives
only its own built output. Local `.output`, test reports and dependencies stay out of the
Docker context.

When the proxy uses a private CA and its hostname is only defined on the host, set the
usual `HTTP_PROXY`, `HTTPS_PROXY` and `NO_PROXY` variables. Include localhost, 127.0.0.1 and
::1 in the bypass list for the local tests. For a proxy named `proxy` on Linux, run

```bash
export E2E_BUILD_PROXY_CA="$NODE_EXTRA_CA_CERTS"  # absolute path to a trusted PEM file
export E2E_BUILD_PROXY_HOST="proxy=$(getent ahostsv4 proxy | awk 'NR==1 {print $1}')"
E2E_UP_SERVICE=wallow-auth ./scripts/e2e.sh
```

For just the container build, use the same variables with

```bash
docker compose -f docker/docker-compose.test.yml -f docker/docker-compose.test.proxy.yml \
  build garage wallow-auth wallow-web bff-example
```

The override forwards Docker's predefined proxy build arguments. The CA is a BuildKit
secret mounted only while installing dependencies. No proxy settings or trust files are
added to runtime services. Leave both `E2E_BUILD_PROXY_*` variables unset for direct builds.

### Driving the backend manually

Use the [manual Compose procedure](../getting-started/developer-guide.md#manual-compose)
to prepare the database and start the API. The standard seed creates an administrator.
For the first-run setup journey, use the disposable E2E runner above so the test starts
without an administrator.

## Configuration

Both apps set `testIdAttribute` to `data-testid`. Their regular suites run in
parallel and use a local dev server unless `E2E_BASE_URL` is supplied. Web also
configures a local BFF for the public route checks. Its separate
`playwright.cross-app.config.ts` starts no server and uses one worker because
journeys share an identity and logout affects other sessions.

## Selectors

Prefer stable IDs for controls, such as `page.getByTestId("login-email")`.
Use kebab-case names derived from the page and element. Check roles, accessible
names or exact text when those are the behavior under test. For example,
[the login journey](https://github.com/bc-solutions-coder/wallow/blob/main/apps/wallow-web/e2e-cross-app/login-journey.spec.ts)
finds a search box by its accessible name. Avoid selectors tied to CSS or layout.

## React Readiness

Both apps stamp `data-app-ready="true"` on the document once React hydration completes, emitted
by `src/shared/components/ready-indicator.tsx`. Wait for that marker before interacting with a page:

```ts
await expect(page.locator("[data-app-ready='true']")).toBeAttached();
```

## Writing a New E2E Test

1. Put a single-app spec under the app's `e2e/` directory. Use Web's `e2e-cross-app/`
   for journeys across services. Keep both outside Vitest's `src/` globs.
2. Document required services and test data. Wait for hydration before interacting
   unless the check specifically exercises the page before hydration.
3. Assert a user-visible result, server response or persisted change that would
   fail on a regression. Run the matching suite above.

## Debugging Failed Tests

```bash
# Headed mode
pnpm --filter ./apps/wallow-auth exec playwright test --headed

# Step through with the inspector
pnpm --filter ./apps/wallow-auth exec playwright test --debug

# Generate an HTML report explicitly. The default reporter is list.
pnpm --filter ./apps/wallow-auth exec playwright test routes.spec.ts --no-deps --reporter=html
pnpm --filter ./apps/wallow-auth exec playwright show-report
```

### Common Failure Patterns

| Symptom                                            | Likely cause                                       | Fix                                                                                         |
| -------------------------------------------------- | -------------------------------------------------- | ------------------------------------------------------------------------------------------- |
| Timeout waiting for `data-app-ready`               | The app failed to hydrate                          | Check the dev server output and the browser console                                         |
| Timeout waiting for a `data-testid`                | Element not rendered, or the testid is wrong       | Verify the attribute in the component                                                       |
| `login.spec.ts` cannot sign in                     | Backend not running, or `admin@wallow.dev` was never created | Run `./scripts/e2e.sh` — in the e2e stack the first seed is deliberately admin-less and `first-run-setup.spec.ts` creates the admin before the second seeder pass grants roles |
| Mail-dependent specs get `ECONNREFUSED` on `:8035` | Mailpit is not up                                  | Use `./scripts/e2e.sh`; the compose file gates `wallow-api` on Mailpit starting             |
| Proxy or API errors                                | `WALLOW_API_INTERNAL_URL` points nowhere           | Point it at your running API (default `http://localhost:5001`)                              |
