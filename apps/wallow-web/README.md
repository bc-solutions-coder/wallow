# wallow-web — Wallow TanStack Start frontend

`@bc-solutions-coder/wallow-web` is the runnable reference frontend for the
Wallow platform. It is a **TanStack Start** (React 19) single-page + SSR app that
consumes the `@bc-solutions-coder/sdk` **Backend-for-Frontend (BFF)** tunnel, so
the browser runs the full same-origin OIDC flow — login → authenticated `/api`
calls with silent token refresh → logout. The BFF keeps tokens out of browser
JavaScript by storing sessions in Valkey/Redis or sealing them in an HttpOnly cookie.

The dashboard covers organizations, settings, MFA and inquiries. The public
`/bff-demo` route demonstrates the BFF separately.

> This app is not published. It is exercised by its own Playwright suite
> (`e2e/`, see [E2E](#e2e)) via `docker/docker-compose.test.yml`, and serves as
> reference wiring for forks.

## Commands

Run from the repo root (pnpm workspace) or with `--filter @bc-solutions-coder/wallow-web`.
No SDK build is needed first — in-repo `@bc-solutions-coder/sdk` resolves to its `src/`, and the
`dist/` exports map is applied at publish time. Build it for `pnpm check:exports` (publint + attw
over a packed tarball), not to typecheck this app.

```bash
pnpm --filter @bc-solutions-coder/wallow-web dev        # vite dev -- TanStack Start SSR + BFF
pnpm --filter @bc-solutions-coder/wallow-web build      # vite build -> .output/server + .output/public
pnpm --filter @bc-solutions-coder/wallow-web start      # node .output/server/index.mjs
pnpm --filter @bc-solutions-coder/wallow-web typecheck  # tsc --noEmit
pnpm --filter @bc-solutions-coder/wallow-web test       # vitest run  (test:watch for watch mode)
```

- **`dev`** runs the TanStack Start dev server (Vite). It server-renders the
  matched route and answers `/health`, `/bff/**`, and `/api/**` through the
  file-based server routes under `src/app/routes/`. Configure the BFF before
  opening the landing page, which checks the current user during SSR.
- **`build`** runs a Nitro-backed `vite build` that emits both environments
  into `.output/`: `.output/server/index.mjs` is the server entry and
  `.output/public` holds the client bundle and static assets.
- **`start`** runs the built server (`node .output/server/index.mjs`). This is
  the entry the `Dockerfile` and the E2E stack use.

## Layout

`src/` is split into three **zones**, and the split is enforced by the
`wallow/zone-dag` lint rule rather than by convention:

- **`app/`** — the host. Routes, router, entries, and anything server-only. Nothing
  outside `app/` may import from it (a spec mounting a real route is the one
  exemption), which is what keeps `node:crypto`/`openid-client` out of the client
  graph.
- **`features/<name>/`** — one directory per vertical. A feature reaches its own
  files relatively and `shared/` by alias; it never reaches a sibling feature, and
  is itself reachable only through its `index.ts` barrel.
- **`shared/`** — what more than one feature genuinely needs. It may reach nothing
  but itself.

Cross-zone imports are spelled as aliases — `@app/*`, `@features/<name>`,
`@shared/*` — so a boundary crossing is visible in the import block. The alias map
lives in `tsconfig.json` `paths` and nowhere else: Vite and vitest both read it
through `resolve.tsconfigPaths`, and `wallow/zone-dag` reads it to know which
zones exist.

| Path                                                                             | Role                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                          |
| -------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `src/app/start.ts`                                                               | The `createStart()` instance: one global request middleware mints a per-request SDK (`createWallowSdk()`) plus the request's `resolveForkLinks()` pair and hands both to the router through `next({ context })`. There is no module-global client and no request-context seam.                                                                                                                                                                                                                                                |
| `src/app/router.tsx`                                                             | `createRouter` + `setupRouterSsrQueryIntegration`, wiring the request's SDK (or a fresh browser one) and a per-request `QueryClient` into the router context.                                                                                                                                                                                                                                                                                                                                                                 |
| `src/app/routes/`                                                                | File-based routes: public `index`, the `dashboard` layout + feature routes, the `bff-demo` BFF smoke route, and the server routes below. New routes are added here — there is no manual route tree to register them in.                                                                                                                                                                                                                                                                                                       |
| `src/app/routes/bff/$.ts`, `src/app/routes/api/$.ts`, `src/app/routes/health.ts` | File-based server routes (single `ANY`/`GET` handler each) delegating to `src/app/lib/bff.server.ts`. See BFF wiring below.                                                                                                                                                                                                                                                                                                                                                                                                   |
| `src/app/lib/`                                                                   | Server-only plumbing: `bff.server.ts`, the lazily-built `createWallowBffServer()` host exposing `handleBffRequest`/`handleApiRequest`/`handleHealthRequest`. It lives in `app/` and not `shared/` precisely because nothing else may import it, and the `.server.` suffix is what makes Start's import protection enforce that — see BFF wiring below.                                                                                                                                                                        |
| `src/app/routeTree.gen.ts`                                                       | Generated by the Start Vite plugin as a side effect of `vite dev`/`vite build` — never hand-edited, no separate `routes:generate` step. It follows the routes because `vite.config.ts` sets `srcDirectory: "src/app"`.                                                                                                                                                                                                                                                                                                        |
| `src/app/styles.css`                                                             | The app's single Tailwind entry, imported for side effects by `app/routes/__root.tsx`.                                                                                                                                                                                                                                                                                                                                                                                                                                        |
| `src/features/<name>/`                                                           | Screen components and a public `index.ts`. Features using SDK data expose their operations through `api.ts`.                                                                                                                                                                                                                                                                                                                                                                                                                  |
| `src/shared/`                                                                    | `components/` (`DashboardLayout` and its `dashboard-destinations` manifest, `SignOut`, `PublicLayout`, `ready-indicator`), `lib/` (`log`, `site-links`, `fork-links`). What used to sit beside them is now shared: the dashboard shell is `@bc-solutions-coder/navigation`, the `QueryClient` factory `@bc-solutions-coder/query`, the current-user query `@bc-solutions-coder/auth`, failure parsing and message resolution `@bc-solutions-coder/api-errors`, and `PageContainer` + `SimpleSelect` `@bc-solutions-coder/ui`. |
| `Dockerfile`                                                                     | Containerizes the app for the E2E stack; its build context is the **repo root** (needs the whole workspace to resolve `workspace:*`). Runs `node .output/server/index.mjs` (Nitro's build output — there is no checked-in `public/` dir).                                                                                                                                                                                                                                                                                     |

### Feature folder shape

Import features through `@features/<name>`. In a feature that accesses the
API, follow [organizations](src/features/organizations/api.ts) and re-export
the generated query options, keys and mutations it uses. Keep hooks local to
the feature until another feature needs them. See the
[frontend state guide](../../docs/development/frontend-state.md).

## BFF wiring

TanStack Start's file-based routing supports server routes: a route module can
export `server.handlers` alongside (or instead of) a UI component. `src/app/lib/bff.server.ts`
lazily builds the SDK's `createWallowBffServer()` host once (memoised, connecting
Redis first when `REDIS_URL` is set) and exposes three async functions —
`handleBffRequest`, `handleApiRequest`, `handleHealthRequest` — each a web
`Request` → `Response` bridge. Three server routes delegate to them with a single
`ANY` (or `GET`) handler apiece, reaching `src/app/lib/bff.server.ts` through a dynamic
`import()` rather than a top-level one, because it pulls in
`@bc-solutions-coder/sdk/server` (`node:crypto`, `openid-client`) and every route
module is a member of the tree the **client** graph also imports:

| Route              | File                       | Handler                                                                                                                                                               |
| ------------------ | -------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `GET /health`      | `src/app/routes/health.ts` | Liveness for the E2E stack — building the BFF server here is what validates OIDC config, so a misconfigured host fails its healthcheck instead of crashing at import. |
| `/bff/login`       | `src/app/routes/bff/$.ts`  | Start OIDC login with PKCE at the public issuer.                                                                                                                      |
| `/bff/callback`    | `src/app/routes/bff/$.ts`  | OIDC redirect URI; exchanges the code and seals the session.                                                                                                          |
| `GET /bff/user`    | `src/app/routes/bff/$.ts`  | Cached session claims and CSRF token, or `401` when anonymous.                                                                                                        |
| `POST /bff/logout` | `src/app/routes/bff/$.ts`  | Requires CSRF for an active session and returns its end-session URL as JSON. An absent session returns 204.                                                           |
| `/api/**`          | `src/app/routes/api/$.ts`  | Reverse proxy to the Wallow API with a `Bearer` token + silent refresh. State-changing methods must carry the `x-csrf-token` header (see [CSRF](#csrf)).              |

`/bff/$` and `/api/$` use a single `ANY` handler rather than a method map: method
policy belongs to the SDK's handlers (a bare `GET /bff/logout` answers `405` +
`Allow: POST`), and a method-filtered route would swallow that as a local 404.

### Session storage

`createBffHandlers(config, store)` and `createApiProxy(config, store)` both take a
`SessionStore`, and **both are given the same instance** — the proxy has to
resolve the sessions the login callback wrote. When `REDIS_URL` is set the app
uses a `ValkeySessionStore` (opaque cookie reference, server-side revocation and
a cross-instance refresh lock); otherwise it falls back to a
`CookieSessionStore`, which seals the whole session into the cookie and needs no
external store. Use Valkey for production [session revocation](../../docs/integrations/bff-pattern.md#choosing-a-session-store).
Set a distinct `BFF_APP_ID` when sharing a host or Valkey with another BFF.

## CSRF

With an active session, `POST`, `PUT`, `PATCH` and `DELETE` through
`/api/**` require a matching `x-csrf-token`. A missing or incorrect token
returns `403 Bff.CsrfInvalid`. Without a session the proxy returns
`401 Bff.SessionMissing`. [Local logout](../../docs/integrations/bff-pattern.md#bff-initiated-logout)
clears cookies and returns `204` when there is no session.

The BFF stores the token at login and makes it available to the browser
in the `/bff/user` response body, and in a readable (non-`HttpOnly`)
companion cookie named `${COOKIE_NAME}-csrf`. The session cookie itself stays
`HttpOnly` — the companion cookie is not a credential on its own.

The [SDK interceptor](../../packages/sdk/src/csrf.ts) reads the companion cookie
on each browser request and attaches the current token to unsafe methods. Use
the SDK's `logout()` helper for the logout POST and subsequent navigation.

## Typed API calls

The typed SDK facade is the SDK's own `createWallowSdk()`, minted per request by
`src/app/start.ts` and read off the router context. After the client is
configured, the **generated typed operations** are pointed at the same-origin
`/api` proxy and send the session cookie — use them instead of raw `fetch`. The
generated client is constructed with `throwOnError: true` and
`responseStyle: 'data'`, so an operation resolves to the response **body** and
**rejects** on a non-2xx rather than resolving an `{ data, error }` envelope.
The BFF and API both report failures as RFC 7807 problem+json, which the SDK
surfaces as an `ApiFailure` from `@bc-solutions-coder/api-errors` — catch it,
do not branch on a returned `error`:

```ts
import { isApiFailure } from "@bc-solutions-coder/api-errors";

try {
  const user = await usersGetCurrentUser({ client: sdk.client });
} catch (cause) {
  if (isApiFailure(cause)) {
    console.error(cause.status, cause.code, cause.title, cause.detail);
  }
}
```

`isApiFailure()` is the supported check — it tests a brand rather than the
constructor, so it holds across bundle boundaries.

In practice a route or component reaches this through the query layer
(`@bc-solutions-coder/sdk/query`) rather than calling the operation directly —
react-query owns the rejection and exposes it as `error`.

## Environment variables

See the [SDK environment table](../../docs/integrations/typescript-sdk.md#environment-variables)
for the variables read by `loadBffConfigFromEnv()` and the `COOKIE_PASSWORDS` rotation rules.

What this app adds on top of that contract:

| Variable | Required | Default | Purpose                                                                      |
| -------- | -------- | ------- | ---------------------------------------------------------------------------- |
| `PORT`   | no       | `3000`  | Listen port. Read by the host (Vite/Nitro), not by `loadBffConfigFromEnv()`. |

Aspire provides local values automatically. In the
shipped Compose stack the two seal secrets are spelled `BFF_COOKIE_PASSWORD` and
`BFF_COOKIE_PASSWORDS`; `docker/docker-compose.production.yml` maps them onto
`COOKIE_PASSWORD` / `COOKIE_PASSWORDS`.

In [E2E Compose](../../docker/docker-compose.test.yml), the browser reaches the
issuer on the API's published port. The Web container reads discovery at
`http://wallow-api:8080/.well-known/openid-configuration`.

## Run locally

Follow the [developer guide](../../docs/getting-started/developer-guide.md#getting-started)
to run Web and Auth with Aspire. For an API you started separately, use the
[manual frontend settings](../../docs/getting-started/developer-guide.md#start-the-frontends).
See [frontend setup](../../docs/development/frontend-setup.md#running-locally) for the production build.

## E2E

Run `pnpm --filter ./apps/wallow-web test:e2e` to check public navigation and
hydration at `/` and `/bff-demo`. The cross-app config starts no services.
Use `./scripts/e2e.sh` to provision and tear down the disposable stack for all
suites, including the external login journey. That journey exercises the
minimal app and the explicitly configured consent flow for its seeded client.
See the [Playwright guide](../../docs/development/testing-e2e.md) for individual runs.

## Observability

See the [fork telemetry guide](../../docs/development/telemetry-contract.md) for the server provider, same-origin relay, configuration and tests. The app uses a single worker provider and drains it through the Nitro close hook. Keep collector credentials on the server.

[Trace a local inquiry](../../docs/getting-started/observability.md) with direct OTLP/HTTP, or use the four registered server settings for browser capture. The relay uses the configured public origin or OIDC redirect origin and the same-origin `/bff/telemetry` route under the app base. Forward trace context only to configured owned destinations. Keep the API URL fixed in server configuration.
