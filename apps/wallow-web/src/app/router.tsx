import { createQueryClient, type QueryClient } from "@bc-solutions-coder/query";
import { createWallowSdk, type WallowSdk } from "@bc-solutions-coder/sdk";
import { createRouter as createTanStackRouter } from "@tanstack/react-router";
import { setupRouterSsrQueryIntegration } from "@tanstack/react-router-ssr-query";
import { getGlobalStartContext } from "@tanstack/react-start";

import { reportUnhandledFailure } from "@shared/lib/unhandled-failure";

import { browserTelemetry } from "@shared/lib/log";
import { routeTree } from "./routeTree.gen";
import { RootErrorBoundary } from "./routes/__root";

/**
 * Where this app's API surface is mounted, as the BROWSER addresses it: the BFF
 * `/api` proxy on this same origin. Spelled out rather than imported from the
 * SDK's `WALLOW_API_MOUNT`, which ships on the Node-only `./server` entry.
 */
const API_MOUNT = "/api";

// The inquiry API is same-origin and never redirects. Other calls preserve
// their redirect behavior and receive no browser trace headers.
const browserTransport: typeof fetch = (input, init) => {
  if (!browserTelemetry) {
    return globalThis.fetch(input, init);
  }
  const request = input instanceof Request ? input : new Request(input, init);
  const url = new URL(request.url);
  if (
    url.origin === location.origin &&
    url.pathname === "/api/v1/inquiries" &&
    request.method === "POST"
  ) {
    return browserTelemetry.fetch(request, { redirect: "error" });
  }
  return browserTelemetry.fetch(input, init);
};

/**
 * The request's SDK off Start's global context, or `undefined` when there is no
 * request in scope. On the server `getGlobalStartContext()` THROWS rather than
 * answering `undefined` — once because no Start context is in the surrounding
 * `AsyncLocalStorage` at all (a spec calling `getRouter()` directly), and once
 * because the global middlewares have not run yet — and neither is an error
 * here: both mean "no request SDK to inherit", which is the browser's answer too.
 */
function readRequestSdk(): WallowSdk | undefined {
  try {
    return getGlobalStartContext()?.sdk;
  } catch {
    return undefined;
  }
}

/**
 * Build the router that boots the wallow-web app. Start calls this ONCE PER
 * REQUEST on the server (and once on the client), so everything it constructs is
 * request-scoped: a fresh `QueryClient` — never a module-global one, which would
 * hand one user's cached data to the next — and the request's own SDK instance.
 *
 * On the server that SDK comes from the global request middleware in `start.ts`,
 * the only place the inbound cookie is in scope; off a request (the browser, and
 * the specs that drive this factory directly) there is nothing to forward, so it
 * mints a same-origin instance against the BFF proxy. Generated query keys
 * include the SDK base URL, so the browser must use the same absolute origin
 * and API mount as start.ts. Without a location or a request (Node tests),
 * only the API mount is available.
 *
 * `setupRouterSsrQueryIntegration` owns the dehydrate/hydrate handoff of the
 * React Query cache across the SSR boundary and installs the single
 * `QueryClientProvider` this app used to wire by hand through a `Wrap`
 * render-prop over a JSON-stringified `dehydrate()` payload. Loaders (router
 * context) and components (React Query hooks) therefore still share ONE cache
 * per request.
 *
 * `onUnhandledFailure` is the failure model's one root hook: every mutation no
 * call site marked handled, and every query that asked to be toasted, lands in
 * `reportUnhandledFailure`, which resolves the sentence through the app
 * registry and toasts it (`shared/lib/unhandled-failure.ts`).
 *
 * `defaultErrorComponent` is the same boundary the root route registers. On a
 * client navigation a match with no error component of its own throws to the
 * root's, but on a server render TanStack paints the error AT the failing
 * match, and without a default that is its stock component — which echoes the
 * error's message. The Start instance (`start.ts`) registers the adapter that
 * keeps such a failure an `ApiFailure` across hydration.
 *
 * The route tree is codegen'd into `src/routeTree.gen.ts` by the Start plugin as
 * a side effect of `vite dev` / `vite build`, so there is no `routes:generate`
 * step to remember.
 *
 * The return type is inferred deliberately: annotating it `AnyRouter` erases the
 * route-tree types that make `Link`/`useParams` typed.
 */
export function getRouter() {
  const queryClient: QueryClient = createQueryClient({
    onUnhandledFailure: reportUnhandledFailure,
  });
  const sdk: WallowSdk =
    readRequestSdk() ??
    createWallowSdk({
      fetch: browserTransport,
      baseUrl: `${globalThis.location?.origin ?? ""}${API_MOUNT}`,
    });

  const router = createTanStackRouter({
    routeTree,
    context: { queryClient, sdk },
    scrollRestoration: true,
    defaultErrorComponent: RootErrorBoundary,
  });

  setupRouterSsrQueryIntegration({ router, queryClient });

  return router;
}

declare module "@tanstack/react-router" {
  interface Register {
    router: ReturnType<typeof getRouter>;
  }
}
