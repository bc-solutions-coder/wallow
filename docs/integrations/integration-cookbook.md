# Integration cookbook: add an app inside a Wallow fork

Use this recipe for a TanStack Start app in the workspace. It follows the
minimal app’s route layout and Web’s SDK and Query integration.

| For…                                                  | Read                                                                                                          |
| ----------------------------------------------------- | ------------------------------------------------------------------------------------------------------------- |
| The full Vite/Vitest/Tailwind wiring of a new app     | [Frontend Setup](../development/frontend-setup.md)                                                            |
| The SDK's entry points, env vars, and session model   | [TypeScript SDK](typescript-sdk.md)                                                                           |
| The query/Zustand boundary and how to add a query     | [Frontend State](../development/frontend-state.md)                                                            |
| The wire protocol, if you are writing a BFF elsewhere | [BFF Pattern](bff-pattern.md)                                                                                 |
| Why the platform mandates a BFF at all                | [Fork Guide → Frontend auth policy](../getting-started/fork-guide.md#frontend-authentication-policy-bff-only) |

Six steps. Each one names the reference file in this repository that already does it, so
you can read a working version rather than trusting a snippet.

---

## 1. Install

**Inside a fork of this repository**, a new app under `apps/` depends on the core workspace
packages as `workspace:*` runtime dependencies — see
[Frontend Setup → Depend on the core packages](../development/frontend-setup.md#1-depend-on-the-core-packages).

For an app in another repository, use [Connect an external app](external-app.md).
The remaining steps use private workspace packages and apply to apps inside a Wallow fork.

## 2. Add `tanstackStart()` to `vite.config.ts`

Use `wallowAppConfig` for dev and production builds. Choose a free port
and register that origin for the BFF. This example keeps routes under
`src/routes`, as in `apps/minimal-app`.

```ts
import { wallowAppConfig } from "@bc-solutions-coder/config/vite/app";
import { wallowStyles } from "@bc-solutions-coder/styles/vite";
import { tanstackStart } from "@tanstack/react-start/plugin/vite";
import react from "@vitejs/plugin-react";
import { nitro } from "nitro/vite";
import { defineConfig } from "vite";

export default defineConfig({
  ...wallowAppConfig({ defaultPort: 3010 }),
  plugins: [
    tanstackStart({
      // Specs are co-located, so a *.test.tsx under src/routes/ would otherwise
      // be codegen'd in as a route.
      router: { routeFileIgnorePattern: String.raw`\.(test|spec)\.(ts|tsx)$` },
    }),
    react(),
    nitro(),
    ...wallowStyles(),
  ],
});
```

Use `routeFileIgnorePattern` for co-located specs. Start regenerates
`src/routeTree.gen.ts` during dev and build. For the `src/app` layout,
`srcDirectory` and import protection, follow `apps/wallow-web/vite.config.ts`
and the [frontend setup guide](../development/frontend-setup.md).

## 3. Mount the splat server routes

Pick the topology first, because it decides which SDK preset sits behind your routes:

| Topology             | Preset                                                                  | Use it when                                                                                                                                                |
| -------------------- | ----------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **BFF tunnel**       | `createWallowBffServer()` (`@bc-solutions-coder/sdk/server`)            | The app signs users in and calls the API on their behalf. Owns an OIDC session; mounts `/bff/**` and `/api/**`                                             |
| **Pure passthrough** | `createApiPassthrough()` (`@bc-solutions-coder/sdk/server/passthrough`) | The app only needs the API on its own origin with no session of its own — an auth frontend, for example. Mounts `/v1/**`, `/connect/**`, `/.well-known/**` |

For this cookbook, use the BFF. [Register an application](bff-pattern.md#1-register-an-oauth-application-in-wallow)
with `/bff/callback` on your app origin and a post-logout URL. Request
`openid profile email offline_access` plus `inquiries.read` and
`inquiries.write` for the example below. Use the
[origin table](bff-pattern.md#the-issuer-differs-per-environment) to select
the public issuer, server discovery URL and API upstream. Set a distinct
`BFF_APP_ID` for apps sharing a cookie host or Valkey. Use `REDIS_URL` in
production to enable per-session revocation.

For either topology, each prefix is one splat route with a **single `ANY` handler**. A method map
would swallow the preset's own method policy (a bare `GET /bff/logout` answers `405` with
`Allow: POST`) as a local 404:

```ts
// src/routes/bff/$.ts
import { createFileRoute } from "@tanstack/react-router";

export const Route = createFileRoute("/bff/$")({
  server: {
    handlers: {
      // Dynamic import: this preset pulls node:crypto + openid-client, and every
      // route module is a member of the tree the CLIENT graph also imports.
      ANY: async ({ request }) => (await import("../../lib/bff.server")).handleBffRequest(request),
    },
  },
});
```

Mount `/api/$` the same way with `handleApiRequest`. Pass the original
request through to preserve peer information. See the two routes in
`apps/minimal-app/src/routes`. In browser code use `loginRedirect("/").href`
for sign-in and call `logout()` from a button handler. The SDK reads the
CSRF cookie on each mutation and sends `POST /bff/logout`. Handle failed
requests and [the no-session case](bff-pattern.md#bff-initiated-logout).

Build the preset **lazily and memoise it at module scope** so importing a route module does
not construct it, and so a config throw cannot take down SSR at bundle-evaluation time.
`apps/wallow-web/src/app/lib/bff.server.ts` (BFF) and `apps/wallow-auth/src/shared/lib/api-passthrough.server.ts`
(passthrough) are the reference implementations; the environment variables each preset reads
are tabulated in [TypeScript SDK → Environment variables](typescript-sdk.md#environment-variables).

## 4. Mint one SDK per request in `src/start.ts`

Server-rendering an authenticated route needs two things a browser tab gets for free: an
absolute origin, because Node's `fetch` cannot resolve a relative `/api`, and the inbound
session cookie, because Node has no cookie jar. Both are request-scoped, and both are
constructor arguments to `createWallowSdk()`:

```ts
// src/start.ts
import { createWallowSdk, type WallowSdk } from "@bc-solutions-coder/sdk";
import { createRequestOriginResolver } from "@bc-solutions-coder/sdk/server/forwarded";
import { createMiddleware, createStart } from "@tanstack/react-start";

const sdkMiddleware = createMiddleware().server(({ next, request }) => {
  const origin = createRequestOriginResolver(process.env)(request);

  const sdk: WallowSdk = createWallowSdk({
    baseUrl: `${origin}/api`,
    cookieHeader: request.headers.get("cookie") ?? undefined,
    internalOrigin: `http://localhost:${process.env.PORT ?? "3010"}`,
  });

  return next({ context: { sdk } });
});

export const startInstance = createStart(() => ({ requestMiddleware: [sdkMiddleware] }));
```

`getRouter()` then lifts that instance into the router context, falling back to a same-origin
browser instance when there is no request in scope:

```ts
// src/router.tsx
const sdk: WallowSdk = readRequestSdk() ?? createWallowSdk({ baseUrl: "/api" });
const router = createTanStackRouter({ routeTree, context: { queryClient, sdk } });
```

`readRequestSdk` is an app helper. See `apps/minimal-app/src/router.tsx`
for `getGlobalStartContext` and the fallback when there is no request.
A server-side SDK instance belongs to one request because it carries that
caller’s cookies. Point `internalOrigin` to your app’s own listener so
server requests still pass through its BFF.

Start also imports `src/start.ts` in the browser bundle. The
`@bc-solutions-coder/sdk/server/forwarded` entry is safe in both graphs.
Keep Node-only imports in server modules and read environment variables
inside the server callback. See `apps/wallow-web/src/app/start.ts` for a
memoized origin resolver and [trusted proxy handling](typescript-sdk.md#client-addresses-behind-a-proxy).

## 5. The first feature: `src/features/<name>/api.ts`

Backend-facing code lives in a **feature folder**, and each one owns exactly one seam file:

```
src/features/inquiries/
├── api.ts                    # the ONLY file importing @bc-solutions-coder/sdk/query
└── components/
    ├── useInquiries.ts
    └── CreateInquiryForm.tsx
```

`api.ts` is a **thin re-export seam** — no wrappers, no hand-written `queryFn`, no local
types. It names the generated artifacts this feature uses and re-exports them by identity:

```ts
// src/features/inquiries/api.ts
export {
  inquiriesGetAllOptions,
  inquiriesGetAllQueryKey,
  inquiriesSubmitMutation,
  queriesForOperation,
  queriesWithTag,
} from "@bc-solutions-coder/sdk/query";
```

See `apps/wallow-web/src/features/inquiries/api.ts` for the complete
inquiries exports. Import request and response types from the SDK to keep
them aligned with the OpenAPI document.

Components then read the request-scoped client off the router context and call the generated
factories:

```tsx
// src/features/inquiries/components/useInquiries.ts
import { useMutation, useQuery, useQueryClient } from "@bc-solutions-coder/query";
import { useRouteContext } from "@tanstack/react-router";

import {
  inquiriesGetAllOptions,
  inquiriesGetAllQueryKey,
  inquiriesSubmitMutation,
  queriesForOperation,
} from "../api";

export function useInquiries() {
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();

  const { data } = useQuery(inquiriesGetAllOptions({ client: sdk.client }));

  const submit = useMutation({
    ...inquiriesSubmitMutation({ client: sdk.client }),
    onSuccess: () => {
      void queryClient.invalidateQueries(
        queriesForOperation(inquiriesGetAllQueryKey({ client: sdk.client })),
      );
    },
  });

  return { inquiries: data, submit };
}
```

The hook returns the response body and a mutation. Submit through
`submit.mutate({ body })`. API failures arrive as `ApiFailure`.
Generated query keys are flat. Use `queriesForOperation(key)` for one
operation or `queriesWithTag("Inquiries")` for a controller. See
[Frontend State](../development/frontend-state.md).

Adding an endpoint is a backend change plus a regen — see
[TypeScript SDK → Generated OpenAPI client](typescript-sdk.md#calling-module-endpoints-the-tanstack-query-layer).
There is no step for hand-writing a factory, because there is no hand-written factory left.

### Testing the feature

`@bc-solutions-coder/testing` ships the seam so specs never mock the SDK:
`createSdkHarness()` (from `./sdk-harness`) builds a real `createWallowSdk()` instance over a
fetch double and records every call; `renderWithWallow()` (from `./render-with-wallow`) mounts
a component with that instance and a fresh `QueryClient` in router context. Component specs run
in real headless Chromium, never jsdom — see [Testing](../development/testing.md).

## 6. The patterns that are gone

Use the SDK’s [published entry points](typescript-sdk.md#overview) and
the workspace package exports. Keep request-specific state out of module
singletons. Pass `sdk.client` explicitly to generated operations, query
options and mutations. Check the repository’s `.oxlintrc.json` for
the imports lint actually restricts.

## See also

- [Frontend Setup](../development/frontend-setup.md) — the complete app bootstrap.
- [TypeScript SDK](typescript-sdk.md) — entry points, env vars, CSRF, and the session model.
- [Frontend State](../development/frontend-state.md) — generated keys, invalidation, Zustand.
- [Fork Guide](../getting-started/fork-guide.md) — the fork workflow and the BFF-only policy.
