# Working on the apps

Run commands from the repository root. Follow the
[developer guide](../docs/getting-started/developer-guide.md#getting-started) for setup.
Aspire owns both dev servers. Start them yourself only with a separately running API.
Workspace packages resolve to source, so the apps need no package build first.
Keep `--configLoader runner` on Vite and Vitest scripts that load workspace TypeScript.

## Choose the right host

- [Web](wallow-web/README.md) uses the SDK's BFF. Keep a single server and session store
  for its auth and API routes, and create a fresh SDK client and query cache per SSR request.
  Start login with a link. Use the SDK's CSRF-protected POST for logout.
- [Auth](wallow-auth/README.md) proxies `/v1`, `/connect` and `/.well-known` through
  `createApiPassthrough`. Preserve the incoming srvx request and every upstream `Set-Cookie`.
  Use `toAppHref` for internal links under `AUTH_BASE_PATH` and `decideReturnUrl` for
  return destinations. Reject unsafe redirects.
- [Minimal app](minimal-app/README.md) demonstrates an external relying party. Keep its
  runtime dependencies installable by external teams. The private configuration preset
  is a development dependency. Its routes live directly in `src/routes`.

## Editing Web and Auth

- Put routes under `src/app/routes`. Vite dev and build regenerate `routeTree.gen.ts`.
  Mark server-only modules `*.server.*`, including Auth's shared proxy and log handlers.
  Keep `importProtection.include` covering `src/**` when Start's `srcDirectory` is `src/app`.
- Follow the app's `tsconfig.json` aliases and local `.oxlintrc.json`. Import features
  through `@features/<name>`. Move code shared by two features into `shared/`.
- Use the [UI catalog](../packages/ui/README.md) and [forms](../packages/forms/README.md).
  Keep backend data in [generated queries](../docs/development/frontend-state.md) and
  global UI state in Zustand. Import React Query through `@bc-solutions-coder/query` and
  current-user helpers through `@bc-solutions-coder/auth`.
- Keep cached data visible on a failed refetch. Use the app's failure message registry.
  Mark a mutation `handledFailure()` when the screen shows the error to avoid a second
  notification. Forms already do this.
- Build Docker images from the repository root. Check the Dockerfile's workspace copy
  steps when dependencies change.

## Verification

Use `pnpm --filter ./apps/wallow-web typecheck` and `pnpm --filter ./apps/wallow-web test`
with the affected app's path. Minimal app has typecheck and build scripts and gets
end-to-end coverage through Web's cross-app suite.

- Use [shared Vitest helpers](../packages/testing/README.md) and real Chromium for DOM
  tests. Use `pnpm lint:tests` for unit tests and stories. Playwright specs run through
  `pnpm lint`.
- For Web's public routes, run `pnpm --filter ./apps/wallow-web test:e2e`.
- Auth's Playwright `main` project depends on `first-run`, which can create the initial
  administrator. To check routes alone, run
  `pnpm --filter ./apps/wallow-auth test:e2e routes.spec.ts --no-deps`.
- Use `./scripts/e2e.sh` for all suites. Web's cross-app config starts no services.
  The external login journey needs Compose's `bff-example` origin and a disposable stack.
  Only set `E2E_SKIP_IMAGE_BUILD=1` if the images already match the current tree.
- Wait for `[data-app-ready='true']` on the page being tested before interaction.
  Prefer stable test IDs for controls. Check roles, accessible names or visible copy
  when they are the behavior under test. See the [Playwright guide](../docs/development/testing-e2e.md).
