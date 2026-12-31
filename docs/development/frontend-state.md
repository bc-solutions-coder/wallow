# Frontend State: TanStack Query vs. Zustand

Web and Auth share query and authentication helpers. The [minimal external app](../integrations/external-app.md)
shows an SDK-only approach without private workspace packages.

## The two stores

Use TanStack Query for API reads. For generated reads,
`@bc-solutions-coder/sdk/query` provides `{operation}Options()` and
`{operation}QueryKey()`. Generated writes have a `{operation}Mutation()` factory.
Check the [generated exports](https://github.com/bc-solutions-coder/wallow/blob/main/packages/sdk/src/generated/@tanstack/react-query.gen.ts)
for the helpers available for a particular operation. Identical keys share a cache
entry within one query client. Freshness depends on the observer and its
`staleTime`. Invalidate the affected reads after a successful write.

Keep transient state local to the component that owns it. For shared UI state,
the navigation package uses Zustand to synchronize the rail and drawer.
Avoid copying query results into a second store.

## The navigation store

`useNavStore` (`packages/navigation/src/nav-store.ts`) is the shell's global nav state and the
model for any UI store a fork adds. Three things about it are load-bearing:

- **Two independent axes, never derived from each other.** `isNavCollapsed` is desktop-only —
  whether the persistent rail is narrowed to icons. `isMobileNavOpen` is mobile-only — whether the
  overlay drawer is showing. Collapsing the rail must not close a drawer, and opening the drawer
  says nothing about how the rail should look when the viewport grows back.
- **It is a store rather than `useState` because of the component tree, not the data.** The
  controls that flip these flags live in `AppShell`'s main column; the rail and drawer that read
  them are siblings. Neither can pass props to the other.
- **It is a module-global singleton**, so `zustand` is a **peer** dependency of
  `@bc-solutions-coder/navigation` and the store is exported from exactly one entry. Two resolved
  copies would mean two stores and a toggle that silently stops moving the rail — the same hazard
  class `@bc-solutions-coder/query` exists to solve for `QueryClient`.

Subscribe with a selector so a component only re-renders for the slice it reads:

```tsx
import { useNavStore } from "@bc-solutions-coder/navigation";

const isNavCollapsed = useNavStore((state) => state.isNavCollapsed);
const toggleNavCollapsed = useNavStore((state) => state.toggleNavCollapsed);
```

## The query facade

Web and Auth import React Query through the private `@bc-solutions-coder/query`
facade. It provides two things.

- **the whole react-query surface, re-exported by reference** — `useQuery`, `useMutation`,
  `useQueryClient`, `QueryClient`, `QueryClientProvider`, `queryOptions`, everything else. The
  re-export is a wildcard on purpose: a hand-kept list would lag react-query, and the first
  missing symbol is where the facade starts eroding.
- **`createQueryClient()`** — the shared client factory every app wires into its router context
  and its `__root` `QueryClientProvider`. Its policy is the contract: `retry: false` (no silent
  backoff, deterministic tests) and a fresh client per call, so one SSR request never shares a
  cache with another. Its one option, `onUnhandledFailure`, is the failure model's root hook:
  every mutation whose `meta` lacks `handledFailure()` reports each failure, and every query
  whose `meta` carries `toastedFailure()` reports once per failure streak. wallow-web passes
  `reportUnhandledFailure` (`src/shared/lib/unhandled-failure.ts`), which resolves the sentence
  through the app registry (`src/shared/lib/failure-messages.ts`), toasts it with the quotable
  reference, and logs one `query.failure.unhandled` warning; the registry provider and
  `FailureToaster` mount once in `__root.tsx` inside the theme provider, and the root error
  boundary renders `FailureBanner` for an API failure (a 404 takes the not-found screen). The
  same boundary is the router's `defaultErrorComponent`, because SSR renders an error at the
  failing match rather than throwing to the root; it paints the public shell only when no
  rendering layout route sits above that match. `start.ts` registers a serialization adapter
  for `ApiFailure`, so a loader failure reaches the browser branded, with status and code,
  instead of as a bare `Error`.

Web, Auth and the shared forms, auth and testing packages import through the facade.
The [root lint configuration](https://github.com/bc-solutions-coder/wallow/blob/main/.oxlintrc.json)
restricts direct imports with scoped exceptions. The SDK exposes a public query
entry with `@tanstack/react-query` as an optional peer. External users of that
entry install the peer directly.

Two things go wrong without it. Version drift is the boring one; the sharp one is **identity** —
two react-query copies in one dependency graph mean two `QueryClientProvider` contexts, and a
`useQuery` from copy B mounted inside a provider from copy A throws `No QueryClient set` at
runtime, in the browser, with a stack that points at neither package.

```ts
// Every consumer — apps and shared packages alike.
import { useMutation, useQuery, useQueryClient } from "@bc-solutions-coder/query";
```

The same import from the raw package fails with the rule's own message: _"Import it from
`@bc-solutions-coder/query` instead. The facade owns the pinned version and the shared client
defaults, and keeps one `QueryClient` context instance across the workspace."_

## The generated key shape

A generated key is a **single-segment array holding one object**, not a hierarchical tuple:

```ts
organizationsGetByIdQueryKey({ client, path: { id } });
// [{ _id: "organizationsGetById", baseUrl: "/api", tags: ["Organizations"], path: { id } }]
```

`_id` is the operation name, `tags` are the operation's OpenAPI tags, and the call arguments
(`path`, `query`, `body`, `headers`) round out the identity. Two consequences follow, and both
drive the rules below:

- **There is no key prefix to invalidate by.** Nothing is built parent-from-child, so
  `invalidateQueries({ queryKey: ["orgs"] })` matches nothing. Subtree sweeps go through the
  curated `invalidations` helpers instead.
- **The key embeds `baseUrl`, not the transport.** A server-side instance and a browser instance
  built with the same `baseUrl` emit byte-identical keys, which is what lets an SSR-primed cache
  hydrate in the browser instead of refetching. `createWallowSdk`'s `internalOrigin` deliberately
  applies inside `fetch` only, so it never reaches the key.

## The rules

- **No inline `queryKey` literals anywhere.** Every key comes from the generated
  `{operation}QueryKey()` builder in `@bc-solutions-coder/sdk/query` — usually indirectly, because
  `{operation}Options()` already carries it. Writing `useQuery({ queryKey: ["orgs", id], ... })` by
  hand in an app is not allowed, even for a one-off screen: it silently forks the cache from every
  other call site that reads the same data.
- **Invalidate through `invalidations`, never by prefix.** `@bc-solutions-coder/sdk/query` exports
  two predicates over the flat keys, and they are the only supported sweeps:
  - `queriesWithTag(tag)` — every cached entry carrying that OpenAPI tag, i.e. everything one
    backend controller serves.
  - `queriesForOperation(exemplarKey)` — every cached entry for one operation whatever arguments
    it was called with. Pass a key built by that operation's `{operation}QueryKey()`, so no call
    site depends on the generator's internal `_id` spelling.
- **Scope paged reads to the signed-in viewer.** In Web, `features/inquiries/api.ts` builds
  the infinite query from the generated operation key. Append audience and the current user
  and organization IDs to that key. Keep the filter in the generated segment and the
  continuation in the page parameter. Use this one factory in the route loader and the
  component. Only the two public IDs from `/bff/user` belong in loader data. Never cache
  that endpoint’s raw response.
- The Web client sends `x-wallow-expected-subject` and `x-wallow-expected-organization`
  on these reads. The SDK proxy rejects a mismatch with the refreshed session before
  contacting the API. An empty organization means the user has no active organization.
  These optional headers cannot select a tenant or grant access. A different tab may have
  changed sessions. Hide previously displayed rows on 401 or 403. Keep rows visible after
  a transient network failure. If the server rejects a continuation, restart at page one.
- **Bind every call to an explicit client.** Generated factories take `{ client }`; pass the
  request-scoped instance from `createWallowSdk(...)`. There is no module-global client to
  configure and nothing to bootstrap before first use.
- **Never re-implement a generated artifact.** If an operation is missing a factory, the fix is to
  regenerate (see [TypeScript SDK](../integrations/typescript-sdk.md)), not to hand-roll a
  `useMutation` with its own `mutationFn` and cache wiring.
- **One-time secrets live in component/mutation state, in NEITHER store.** MFA enrollment's QR
  code and TOTP secret, or a freshly minted OAuth client secret, are shown to the user exactly
  once and must never be cached or persisted: they are not backend data with a stable identity
  (a second fetch mints a _new_ secret, it doesn't return the old one), and they are not
  reusable UI state either. Keep them in local component state (or the resolved value of a
  `useMutation` call) that unmounts with the screen — see `apps/wallow-auth/src/features/mfa-enroll/
components/MfaEnrollForm.tsx`, which threads the enrollment secret and QR URI through `useState`
  scoped to the enroll flow, never through Zustand or the query cache.

## The shared auth package

`@bc-solutions-coder/auth` (`packages/auth`) owns the workspace's auth state — who is signed in,
what they may do, and the `beforeLoad` primer routes gate on. One browser-safe entry, `.`:

| Export                                       | What it is                                                                                                                             |
| -------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------- |
| `currentUserQuery(client)`                   | The canonical `queryOptions` for the signed-in user; resolves `null` when anonymous.                                                   |
| `useCurrentUser(client)`                     | `useQuery(currentUserQuery(client))` — how a screen reads the user.                                                                    |
| `ensureCurrentUser({ queryClient, client })` | `ensureQueryData` over the same query, for a route's `beforeLoad`.                                                                     |
| `type CurrentUser`                           | The API's response plus the `sub` the SDK's `requireAuth` guard keys off.                                                              |
| `hasRole`, `hasPermission`, `isAdmin`        | Membership over `CurrentUser.roles` / `.permissions` (`isAdmin` = `hasRole(user, "admin")`). Roles are case-insensitive, permissions case-sensitive — both mirror the server. |
| `requireAuth`, `loginRedirect`               | The SDK's route guards, re-exported **by reference** so an app's auth imports come from one package.                                   |

**No app defines its own current-user query.** Before this package existed, wallow-web and
wallow-auth each carried one and they had already drifted (wallow-auth's copy had no `staleTime`
and no `sub`). Two definitions of "who is signed in" is what the package exists to end. Neither
is authorization: `hasRole`/`hasPermission` gate UI, and the API re-checks every role and
permission on every request.

Nothing here imports a router — `useCurrentUser` and `ensureCurrentUser` take the client and the
query client as arguments, which screens read off their router context.

### The current user query

Both apps read the signed-in user through `currentUserQuery` from `@bc-solutions-coder/auth`
rather than each maintaining its own auth-state store. It is the **generated** operation and the
**generated** key (`usersGetCurrentUserQueryKey`), so an invalidation raised anywhere in the app
reaches it:

```ts
import { currentUserQuery, ensureCurrentUser, useCurrentUser } from "@bc-solutions-coder/auth";

// In a component.
const { data: user } = useCurrentUser(sdk.client);

// In a route's `beforeLoad` — the same query, primed into the cache before the gate runs.
const gateUser = await ensureCurrentUser({ queryClient, client: sdk.client });
```

`useCurrentUser` **is** `useQuery(currentUserQuery(client))` and `ensureCurrentUser` **is**
`ensureQueryData` over the same options, so all three read one cache entry. Reach for
`currentUserQuery` yourself — with `useQuery` from `@bc-solutions-coder/query` — only when a call
site needs to override an option.

Two behavioural contracts its callers depend on:

- **A 401 is the answer "anonymous", not a failure.** The SDK's `getCurrentUser` softens it and
  the query resolves `null`, which is why a signed-out visitor reaches a route's login gate
  instead of its error boundary. **Only** 401 is soft — a 500 still reaches the caller, or a
  backend outage would sign every real user out.
- **Observers consider user data fresh for 30 seconds.** The route helper uses
  `ensureQueryData`, which can return an existing entry even when stale. It
  fetches on a cache miss. See the [auth package](https://github.com/bc-solutions-coder/wallow/blob/main/packages/auth/README.md).

Pass the **request-scoped** client (`context.sdk.client`), never a module-global one: that
instance is what carries the session cookie and the internal origin an SSR render needs, so one
query works on both sides.

## How to add a query

1. **Regenerate after a contract change.** Follow
   [SDK generation](../integrations/typescript-sdk.md#keeping-the-sdk-in-step-with-the-api)
   for the snapshot and both generated trees. Full CI checks the document emitted
   at build time.

2. **Re-export the generated helpers you use** in `src/features/<name>/api.ts`.
   A feature that renders static content may have no API module.

   ```ts
   // src/features/organizations/api.ts
   export {
     organizationsAddMemberMutation,
     organizationsGetMembersOptions,
     organizationsGetMembersQueryKey,
     queriesForOperation,
     queriesWithTag,
   } from "@bc-solutions-coder/sdk/query";
   ```

3. **Call the generated factory** from the component or route loader, binding the request-scoped
   client. The hooks come from the facade, the factories from the seam:

   ```ts
   import { useQuery } from "@bc-solutions-coder/query";

   import { organizationsGetMembersOptions } from "../api";

   const members = useQuery(organizationsGetMembersOptions({ client: sdk.client, path: { id } }));
   ```

4. **Write through the matching mutation factory**, and sweep what the write invalidated:

   ```ts
   import { useMutation, useQueryClient } from "@bc-solutions-coder/query";

   import {
     organizationsAddMemberMutation,
     organizationsGetMembersQueryKey,
     queriesForOperation,
   } from "../api";

   const queryClient = useQueryClient();
   const addMember = useMutation({
     ...organizationsAddMemberMutation({ client: sdk.client }),
     onSuccess: (): void => {
       void queryClient.invalidateQueries(
         queriesForOperation(organizationsGetMembersQueryKey({ client: sdk.client, path: { id } })),
       );
     },
   });
   ```

   Reach for `queriesWithTag("Organizations")` instead when a write invalidates a whole feature's
   worth of reads rather than one operation's.

## See also

- [Frontend Setup](frontend-setup.md) — app bootstrap, shared packages, styling, and testing.
- [Component Library](component-library.md) — the `@bc-solutions-coder/ui` catalog the nav shell
  composes onto.
- [Forms](forms.md) — how a form submits through one of those generated mutation factories, and how
  the failure it returns is split between the field messages and the form-level banner.
- [TypeScript SDK](../integrations/typescript-sdk.md) — the SDK's public entry points and the BFF
  session model the query layer's `queryFn`s run inside.
- [Integration Cookbook](../integrations/integration-cookbook.md) — the `features/<name>/api.ts`
  seam convention these rules are consumed through, end to end.
