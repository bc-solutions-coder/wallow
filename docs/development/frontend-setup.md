# Frontend Setup Guide

Wallow's frontend is two separate TanStack Start (React) applications:

- **`apps/wallow-auth`** -- Login, register, password reset, email verification, MFA enrollment, consent
- **`apps/wallow-web`** -- Dashboard, settings, public pages

Both are part of the pnpm workspace and talk to `Wallow.Api` (the headless backend) for all
backend operations. They share branding configuration via `packages/styles/branding.json`,
consumed through the `@bc-solutions-coder/styles` package, which also owns the entire
Tailwind v4 build (see [Styling and Tailwind Setup](#styling-and-tailwind-setup)).

Each app hosts itself: TanStack Start owns the dev server, SSR, and route codegen, and
`vite build` emits a [Nitro](https://nitro.build/) server bundle the app runs with
`node .output/server/index.mjs`. There is no shared host runtime and no hand-rolled dev
server — an app's backend-facing surface is just **server routes** (`src/app/routes/` in the
two zoned apps, `src/routes/` in a flat one), each delegating to a preset from
`@bc-solutions-coder/sdk/server`.

The two apps use the two different presets:

- `wallow-auth` mounts `createApiPassthrough()` (from `@bc-solutions-coder/sdk/server/passthrough`)
  on `/v1/**`, `/connect/**`, and `/.well-known/**`, so the OIDC endpoints appear on the auth
  origin without the browser ever crossing origins. The passthrough owns no session: it forwards
  the request and returns the upstream response, `Set-Cookie` included, verbatim.
- `wallow-web` mounts `createWallowBffServer()` (from `@bc-solutions-coder/sdk/server`) on
  `/bff/**` and `/api/**`: its server holds the OIDC token set in a session and proxies
  `/api/**` to the API with a bearer token attached.

## Project Structure

For local ports and launch commands, start with the
[developer guide](../getting-started/developer-guide.md#getting-started).
Use the [Web README](https://github.com/bc-solutions-coder/wallow/blob/main/apps/wallow-web/README.md)
and [Auth README](https://github.com/bc-solutions-coder/wallow/blob/main/apps/wallow-auth/README.md)
for each app's routes, features and server entry points. Both organize `src/` into
`app/`, `features/<name>/` and `shared/`. The external
[minimal app](https://github.com/bc-solutions-coder/wallow/blob/main/apps/minimal-app/README.md)
uses the flat layout with routes in `src/routes/`.

### The zone rules

Cross-zone imports are spelled as **aliases**, so a boundary crossing is visible in the import
block; relative specifiers stay correct — and required — *within* a zone.

| Zone            | May reach                                                            |
| --------------- | -------------------------------------------------------------------- |
| `app/`          | itself (relatively), `@features/<name>` (barrel only), `@shared/*`   |
| `features/<x>/` | its own feature (relatively), `@shared/*`                            |
| `shared/`       | itself (relatively) and nothing else                                 |

Use `.server.ts` for server-only modules. Web keeps the BFF under `src/app/lib/`.
Auth's shared server code includes `src/shared/lib/api-passthrough.server.ts` and
`src/shared/lib/log-ingest.server.ts`. Keep these imports out of browser code.

Declare aliases in each app's `tsconfig.json`. Vite and the Vitest projects
use `resolve.tsconfigPaths`. Web and Auth enable `wallow/zone-dag` in their
`.oxlintrc.json` files. The rule allows test files to import `@app/*` to mount
real routes. For the other boundaries, see the
[lint rules](https://github.com/bc-solutions-coder/wallow/blob/main/packages/lint/README.md).

## New App Bootstrap

An in-repo app owns its routes, router and Vite configuration. Use the
[package index](https://github.com/bc-solutions-coder/wallow/blob/main/packages/README.md)
to choose shared functionality. The styles and config packages are private to
the workspace. For a separate repository, use the
[external app guide](../integrations/external-app.md).

The steps below build the **flat** shape — the right starting point for an app
with a handful of routes. Adopt the
[zones](#the-zone-rules) once the app grows features worth keeping apart: move
`routes/`, `router.tsx`, `start.ts`, `styles.css` and any server-only module under
`src/app/`, declare the zone aliases in `tsconfig.json` `paths` with
`resolve.tsconfigPaths: true` in `vite.config.ts` and each vitest project, and set
`srcDirectory: "src/app"` alongside
`importProtection: { include: ["src/**"] }` in `vite.config.ts`. That second option
is not optional — without it Start scopes its env-boundary check to `srcDirectory`
and silently stops checking `features/` and `shared/`.

### 1. Depend on the core packages

Here is the workspace portion of an in-repo app's `package.json`. The
`config` development dependency provides the Vite preset used below.

```json
{
  "dependencies": {
    "@bc-solutions-coder/env": "workspace:*",
    "@bc-solutions-coder/query": "workspace:*",
    "@bc-solutions-coder/sdk": "workspace:*",
    "@bc-solutions-coder/styles": "workspace:*",
    "@bc-solutions-coder/testing": "workspace:*",
    "@bc-solutions-coder/ui": "workspace:*"
  },
  "devDependencies": {
    "@bc-solutions-coder/config": "workspace:*"
  }
}
```

Add `logger` and `utils` as soon as the app records an event or reaches for a shared
helper, `forms` when it renders its first form, `auth` when it has a signed-in user, and
`navigation` when it grows a shell.

The Start runtime itself (`@tanstack/react-start`, `@tanstack/react-router`,
`@tanstack/react-router-ssr-query`) is pinned **exactly**, with no `^`, in every
app — these packages move together and a floating range silently mixes
incompatible plugin/runtime versions. `nitro` and `@vitejs/plugin-react` are
`devDependencies`; copy the versions from `apps/wallow-auth/package.json`.

### 2. CSS entry (`src/styles.css`)

Three lines:

```css
@import "@bc-solutions-coder/styles/styles.css";
@import "@bc-solutions-coder/ui/source.css";
@source "./";
```

The first line pulls in the Tailwind base layer and branding-driven theme
tokens. The second makes Tailwind scan `@bc-solutions-coder/ui`'s component tree
(Tailwind v4 skips `node_modules`, so the package ships its own `@source`
declaration for the app to import); omit it if the app does not use
`@bc-solutions-coder/ui`. The `@source "./"` is the one line every app must own —
Tailwind resolves `@source` relative to the declaring stylesheet, so the shared
packages can never scan the app's own component tree on its behalf.

Import this file **for side effects** once, from `src/routes/__root.tsx`:

```ts
import "../styles.css";
```

Do not also emit a stylesheet `<link>` from the root route's `head()`. Start's
client and SSR builds hash the emitted CSS independently, so a hand-written link
points at a hash only one of them produced — dev looks fine and the production
build serves an unstyled page.

The rest of the pipeline — the workspace dependency and the `wallowStyles()`
plugin this entry is compiled by — is in
[Styling and Tailwind Setup](#styling-and-tailwind-setup).

### 3. Vite config (`vite.config.ts`)

One config serves dev and builds production. It spreads `wallowAppConfig({ defaultPort })`
from `@bc-solutions-coder/config/vite/app` — the preset every app in the workspace builds
with, which owns `server.port` (reading `process.env.PORT`), the SSR graph, the
`use-sync-external-store` aliases, and the `copyPublicDir` restore — and then composes four
plugins in this order:

```ts
import { wallowStyles } from "@bc-solutions-coder/styles/vite";
import { tanstackStart } from "@tanstack/react-start/plugin/vite";
import react from "@vitejs/plugin-react";
import { nitro } from "nitro/vite";
import { defineConfig } from "vite";

import { wallowAppConfig } from "@bc-solutions-coder/config/vite/app";

/** The port a bare `pnpm dev` lands on. */
const DEFAULT_PORT = 3010;

export default defineConfig({
  ...wallowAppConfig({ defaultPort: DEFAULT_PORT }),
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

`defaultPort` matters because `vite dev` binds 3000 when `PORT` is unset and every fixture
(Playwright, compose, Aspire) expects the app's own port.

Two things this config must **not** do:

- **Never set `vite: { installDevServerMiddleware: true }`.** The Start plugin
  auto-detects that `nitro()` installs a non-runnable SSR environment and skips
  its own dev middleware; forcing the option on makes `vite dev` fail to boot
  with "cannot install vite dev server middleware for TanStack Start".
- **Never add a `routes:generate` script or a `tsr.config.json`.** The Start
  plugin regenerates `src/routeTree.gen.ts` as a side effect of `vite dev` and
  `vite build`.

The `use-sync-external-store` aliases the preset supplies are what keep an app
that renders Base UI components on a single React: without them the production
build loads a second React at runtime and every store-backed Base UI part throws
"Invalid hook call" during SSR. That is one of the reasons the preset exists —
do not hand-roll the alias (or the port read) per app.

### 4. Vitest config via the testing preset (`vitest.config.ts`)

`createVitestProjects` returns the node + headless-Chromium two-project split. A
simple app supplies nothing at all — a `*.test.tsx` spec that renders via
`react-dom/server` and never mounts a live DOM is named `*.ssr.test.tsx` and the
preset routes it onto the node project by convention:

```ts
import { createVitestProjects } from "@bc-solutions-coder/testing";
import { defineConfig } from "vitest/config";

const { node, browser } = createVitestProjects();

export default defineConfig({ test: { projects: [node, browser] } });
```

`createVitestProjects` also accepts `extraBrowserOptimizeDeps` (packages a linked
workspace dependency drags in, which Vite does not pre-bundle by default), the
`browserPlugins` / `browserSetupFiles` pass-throughs an app uses to give the
browser project real CSS, and `nodeProjectOverrides` for anything else the node
project needs. `apps/wallow-web/vitest.config.ts` is the fullest example: it
states `resolve` and `ssr.noExternal` once at the config root, pulls them into
both projects with `extends: true`, and adds a browser-only alias on top.

### 5. Server routes (`src/routes/**`), not host files

There are no host files. A route module can export `server.handlers` alongside
(or instead of) a UI component, and that is the entire backend-facing surface —
the same files in dev (`vite dev`) and in the built Nitro bundle. A splat route
handles a whole prefix:

```ts
// src/routes/v1/$.ts — everything under /v1 goes to the API
import { createFileRoute } from "@tanstack/react-router";

import { handleApiPassthrough } from "@shared/lib/api-passthrough.server";

export const Route = createFileRoute("/v1/$")({
  server: { handlers: { ANY: ({ request }) => handleApiPassthrough(request) } },
});
```

Use a single `ANY` handler rather than a method map: method policy belongs to the
SDK preset (a bare `GET /bff/logout` answers `405` + `Allow: POST`), and a
method-filtered route would swallow that as a local 404.

The preset behind the handler is built **lazily and memoised at module scope**,
so importing the route module does not construct it:

```ts
// src/shared/lib/api-passthrough.server.ts
import {
  createApiPassthrough,
  type ApiPassthrough,
  type PeerRequest,
} from "@bc-solutions-coder/sdk/server/passthrough";

let passthrough: ApiPassthrough | undefined;

export function handleApiPassthrough(request: PeerRequest): Promise<Response> {
  passthrough ??= createApiPassthrough();
  return passthrough.handle(request);
}
```

Two rules the reference apps encode:

- **Pass the runtime's request through, never a copy.** The preset reads the peer
  address from `request.ip` (srvx supplies it; a WHATWG `Request` has no socket)
  and stamps the resolved caller onto the upstream `X-Forwarded-For` — believing a
  fronting proxy's own `X-Forwarded-*` only when the peer is inside
  `WALLOW_TRUSTED_PROXIES`. Do **not** build a `new Request(request, { headers })`:
  it throws at runtime because the copy constructor reads a private field srvx's
  request class does not have, and a copy that did work would lose `ip`. Need to
  change the URL (a base-path rebase)? Mutate the inbound request in place.
- **Reach a Node-only module through a dynamic `import()`** when the preset pulls
  in `node:crypto`/`openid-client` (as `createWallowBffServer` does). Every route
  module is a member of the tree the **client** graph also imports, so a top-level
  import breaks browser-mode specs on externalised Node builtins.
  `apps/wallow-web/src/app/lib/bff.server.ts` is the reference. It lives in the `app` zone,
  not `shared/`, precisely so nothing else can import it — and the `.server.` suffix is what
  makes that a build error rather than a convention. Start's import protection denies an
  imported file matching `**/*.server.*` from the client graph; it does **not** know that
  `redis` or `node:crypto` are server-only, so a plainly-named wrapper around them builds
  clean and ships to the browser. Name every server-only module `*.server.*`. Start's own
  import protection is what enforces it at build time — a client module reaching a
  `*.server.*` file fails the build, not a spec.

`src/start.ts` completes the picture: `createStart()` registers a global request
middleware that mints one SDK **per request** (never per module — a module-global
client shared across concurrent renders leaks one user's forwarded cookie into
another user's render) and hands it down the Start context, which `getRouter()`
lifts into the router context.

### 6. What the app still owns

The shared packages leave exactly the app-specific surface to the app:

- **Router, routes, and route components** — file-based routing under `src/routes/`
  (`src/app/routes/` once an app is zoned),
  composing `@bc-solutions-coder/ui` components (`import { Button, Card, Dialog } from "@bc-solutions-coder/ui";`).
  The app writes screens, not primitives: dialogs, menus, selects, and form controls all come from the
  shared catalog rather than hand-rolled markup. See [Component Library](component-library.md).
- **Server routes and hosting** — which prefixes it serves and which SDK preset sits
  behind them (`src/routes/**` and the module behind them; `src/app/routes/**` +
  `src/app/lib/` once an app is zoned), plus its own `vite.config.ts`,
  `Dockerfile`, and `PORT` default. A same-origin reverse proxy like wallow-auth's
  `createApiPassthrough`, or a BFF token tunnel like wallow-web's
  `createWallowBffServer` — the presets are shared, the mounting is per-app.
- **Backend-facing slices** — its own `src/features/**`, each with an `api.ts` that
  re-exports the SDK's `./query` layer (the generated `{op}Options()` / `{op}Mutation()`
  factories) so routes and components import data access from `./api` and never reach into
  the SDK directly — and the request middleware in `src/start.ts` that mints one
  `createWallowSdk()` instance per request for the router to lift into route context. See
  [Frontend State: TanStack Query vs. Zustand](frontend-state.md) for the query/Zustand
  boundary and the three-step pattern for adding a new query.

Branding, theme tokens, the component library, the auth client, and the test
harness all stay in the shared packages — no source changes needed to rebrand,
and nothing cross-cutting is duplicated into the app. Hosting is the deliberate
exception: it belongs to TanStack Start and the app's own config.

## Component Library

Both apps build their screens from `@bc-solutions-coder/ui`, the shared Base UI + CVA catalog:

```tsx
import { Button, Card, Dialog } from "@bc-solutions-coder/ui";
import { buttonRecipe } from "@bc-solutions-coder/ui/button";
```

**[Component Library](component-library.md) is the reference** — the catalog itself, both import
styles, multi-part namespaces, the `surface` axis, theming, and the steps for adding a component.
It is the only page that states the catalog's size; this one deliberately does not repeat it.

One app-level rule belongs here rather than there: copy — headings and body text alike — goes
through the catalog's `Text` primitive (or `PageHeader` for a page title, `MutedText` for secondary
copy) rather than a raw `p`/`span`/`h1`–`h6`, so the type scale is decided in one place. In
`apps/wallow-web` an app-local oxlint rule enforces it; the other apps follow it by convention.

## Forms

Screens do not wire form controls to state by hand. `@bc-solutions-coder/forms` layers TanStack Form
state onto the `ui` catalog. An app adds it once it renders a form — `wallow-auth` and `wallow-web`
both do, `minimal-app` does not:

```tsx
<AppForm form={form} testIdPrefix="organization-create">
  <form.AppField name="name">
    {(field) => <field.TextField label="Name" testId="organization-name" />}
  </form.AppField>
  <FormError />
  <SubmitButton>Create organization</SubmitButton>
</AppForm>
```

One `useAppForm` call holds the zod schema, the generated `{operation}Mutation({ client })` and the
success work; the shell owns the `<form>` element, the pending state and the RFC 7807 error split,
and every `data-testid` is derived from `testIdPrefix`. See [Forms](forms.md).

## Testing

Frontend specs run under **Vitest 5 browser mode**: any component/DOM test executes in real
headless Chromium via the Vitest `playwright` provider (`@vitest/browser-playwright` +
`vitest-browser-react`) — **jsdom, happy-dom, and jest are not used**. `pnpm test` is the same
command as before but now drives a real browser for component specs; each app's `vitest.config.ts`
splits a `node` project (pure-logic `*.test.ts`) from a `browser` project (`*.test.tsx`).
`packages/ui` adds a third `storybook` project that runs every component story as a test case, and
neither app may mock `@bc-solutions-coder/ui` — see [Component Library](component-library.md#how-it-is-tested).

End-to-end tests are per-app `@playwright/test` suites (`apps/wallow-auth/e2e/`,
`apps/wallow-web/e2e/`), run with `pnpm --filter ./apps/<app> test:e2e` or the one-command
`./scripts/e2e.sh` runner. See [frontend tests](testing.md#frontend-tests) and [E2E testing](testing-e2e.md).

## Running Locally

Follow the [developer guide](../getting-started/developer-guide.md#getting-started)
to start both apps with Aspire. If the API runs separately, use the
[manual frontend settings](../getting-started/developer-guide.md#start-the-frontends)
for Auth's proxy and Web's BFF. Workspace exports resolve to source, so Vite can run
without building the shared packages first.

### Test a production build

Build Auth and run the same Nitro entry point its container uses. Stop the dev server
first and set `WALLOW_API_INTERNAL_URL` to your API address if it differs from the
[local default](../getting-started/developer-guide.md#local-services).

```bash
pnpm --filter ./apps/wallow-auth build
PORT=3002 pnpm --filter ./apps/wallow-auth start
```

Vite emits `.output/server/index.mjs` and the static assets in `.output/public`.
Nitro reads `PORT` at runtime. For development, pass a distinct `defaultPort` to
`wallowAppConfig` from `@bc-solutions-coder/config/vite/app`. The preset handles
the `PORT` override. A changed origin also needs matching OIDC registration and callbacks.

## Styling and Tailwind Setup

`@bc-solutions-coder/styles` owns the entire Tailwind v4 pipeline: the Tailwind compiler plugin,
the brand-assets (icon/logo) static-file wiring, and the theme token CSS emitted from
`packages/styles/branding.json`. Bootstrapping a new TanStack Start app in this workspace needs only three
steps:

1. **Add the workspace dependency** to the app's `package.json`:

   ```json
   {
     "dependencies": {
       "@bc-solutions-coder/styles": "workspace:*"
     }
   }
   ```

   No `@tailwindcss/vite` or `tailwindcss` devDependency is needed — `@bc-solutions-coder/styles`
   depends on both directly and re-exports the Vite plugin.

2. **Register `wallowStyles()`** (from `@bc-solutions-coder/styles/vite`) in the app's Vite
   plugin list. There is exactly one place to do this — the app's single
   `vite.config.ts`, which serves dev and builds production alike:

   ```ts
   import { wallowStyles } from "@bc-solutions-coder/styles/vite";

   export default defineConfig({
     plugins: [react(), ...wallowStyles()],
     // ...
   });
   ```

   `wallowStyles()` returns a `PluginOption[]` containing the Tailwind compiler plugin and a
   brand-assets plugin that points `publicDir` at the shared package's `assets/` directory
   (brand icon, etc.) through its own `config()` hook — the app never sets `publicDir` itself.
   Because `nitro/vite` turns the client environment's `copyPublicDir` off, an app must set
   `environments.client.build.copyPublicDir: true` back on or those brand assets 404 in the
   built output while dev still serves them (see [New App Bootstrap](#new-app-bootstrap)).

3. **Create the CSS entry** at `src/styles.css` — the three lines, what each one does, and how the
   app imports it are in [CSS entry (`src/styles.css`)](#2-css-entry-srcstylescss).

That's the entire setup — nothing else is required. No per-app `@tailwindcss/vite`
devDependency, no manual `publicDir` wiring, no explanatory boilerplate duplicated into the
app's own CSS file (the shared package's `styles.css` already documents the `@source`
constraint).

### Docker builds

Because the app's Tailwind build depends on `@bc-solutions-coder/styles` and, transitively, on
`packages/styles/branding.json`, an app's Dockerfile must, before building the app image:

- `COPY packages/styles/package.json packages/styles/` alongside the other workspace manifests
  (before `pnpm install --frozen-lockfile`)
- `COPY packages/styles packages/styles` (before the build step) — this also brings in
  `branding.json`, which lives at the package root, so it needs no COPY line of its own

No package build step is needed before the app build. In-repo, every
`@bc-solutions-coder/*` exports map resolves to the package's `src/`, so the app's single
`vite build` compiles workspace package source — styles and `branding.json` included —
directly; nothing resolves through `dist/`. (Verified by building and running both app
images with no package build step: both serve fully branded pages.)

`apps/wallow-auth/Dockerfile` and `apps/wallow-web/Dockerfile` are the reference examples.

## Branding Customization

Edit `packages/styles/branding.json` to customize identity across both apps:

```json
{
  "appName": "YourProduct",
  "appIcon": "your-icon.svg",
  "tagline": "Your product tagline",
  "theme": {
    "defaultMode": "dark",
    "light": { "primary": "oklch(0.55 0.15 250)" },
    "dark": { "primary": "oklch(0.65 0.15 250)" }
  }
}
```

### Branding Ownership

The canonical branding schema lives in `packages/styles` (`@bc-solutions-coder/styles`,
`src/branding.ts`), the TypeScript source of truth that parses `packages/styles/branding.json` and
emits the theme CSS every frontend consumes.

**The [Configuration Guide](../getting-started/configuration.md#branding) documents every key**, the
runtime-overridable pair, and what each theme token is for. Deliberately not repeated here — a
second key list is a second thing to keep in step.

### CSS Variable Customization

Theme colors from `branding.json` are emitted as CSS custom properties by
`@bc-solutions-coder/styles`. The tokens use OKLCH color format and map to standard shadcn/ui
variable names:

```
--background, --foreground, --card, --card-foreground,
--popover, --popover-foreground, --primary, --primary-foreground,
--secondary, --secondary-foreground, --muted, --muted-foreground,
--accent, --accent-foreground, --destructive, --destructive-foreground,
--border, --input, --ring, --radius,
--sidebar, --sidebar-foreground, --sidebar-accent,
--success, --success-foreground,
--warning, --warning-foreground
```

The `sidebar-*`, `success-*` and `warning-*` families — **seven** mappings in `styles.css` — carry a
**two-level fallback** the older tokens do not need, for example
`--color-sidebar: var(--sidebar, var(--foreground))` and
`--color-warning: var(--warning, var(--primary))`. When a fork keeps its own
palette during a [content merge](../getting-started/fork-guide.md#merge-driver-setup),
these mappings supply a color even if the newer keys are missing.

The `sidebar-*` family is the theme's general **inverted-surface** family, named after its first
consumer rather than after what it now means (only one of its current consumers is an actual
sidebar). The name is deliberately not being changed: `branding.ts` merges a per-client theme
override over the fork's palette **by key name**, so a stored override still spelled `sidebar`
would silently stop applying the moment the fork renamed the key.

### Adding a New Design Token

Adding a new semantic design token — `warning` and `success` already ship, so pick a genuinely new
name — touches exactly **two files**; nothing per-app needs to change:

1. **`packages/styles/branding.json`** — add the new key under both `theme.light` and `theme.dark` with
   an OKLCH value.
2. **`packages/styles/styles.css`** — add the matching `@theme` mapping (e.g.
   `--color-info: var(--info, var(--primary));`) so Tailwind exposes it as a utility class. Give
   new tokens a fallback to an existing value so older palettes continue to render.

`packages/styles/src/branding.ts` parses `packages/styles/branding.json` and emits every `theme.light`/
`theme.dark` key as a CSS custom property at render time, so no app-level code references the
token directly — apps just use the Tailwind utility (`bg-info`, `text-info`, etc.) once
it exists in `styles.css`. `packages/styles/src/theme-css.test.ts` guards this rule: it asserts
every CSS variable emitted from `forkBranding.theme` has a corresponding `@theme` mapping in
`styles.css`, so a forgotten step 2 fails the build instead of silently rendering an unstyled
token.

## Dark Mode

`@bc-solutions-coder/styles` emits three custom-property blocks from `packages/styles/branding.json` — a
`:root` block carrying the fork's `theme.defaultMode` palette, plus a `.dark` and a `.light` block.
Nothing in that package puts either class on the document; activation is the app's job, and it takes
three lines in `src/app/routes/__root.tsx`. Both `apps/wallow-web` and `apps/wallow-auth` wire it
identically:

```tsx
import { DocumentStyles, ReadyIndicator, ThemeProvider, ThemeScript } from "@bc-solutions-coder/ui";

<html lang="en" className={branding.defaultMode}>
  <head>
    <HeadContent />
    <DocumentStyles themeCss={renderThemeStyle(branding)} stylesheetHref={null} />
    <ThemeScript defaultMode={branding.defaultMode} />
  </head>
  <body>
    <ThemeProvider defaultMode={branding.defaultMode}>{children}</ThemeProvider>
    <ReadyIndicator />
    <Scripts />
  </body>
</html>;
```

Each piece answers a different problem:

- **`className={branding.defaultMode}` on `<html>`** is the server's best guess. It makes the fork's
  default scheme resolve with no client JS at all.
- **`<ThemeScript/>` in `<head>`** corrects that guess. It is a blocking inline script — no `defer`,
  no `async` — that reads `localStorage` and `matchMedia` synchronously and stamps the resolved class
  on `document.documentElement` **before first paint**. Without it a visitor who chose dark sees the
  fork default flash past on every entry into the app.
- **`<ThemeProvider/>`** publishes what the script already decided, through `useSyncExternalStore`,
  and owns the setter `ThemeToggle` calls. It deliberately does **not** compute the class in an
  effect: the script has decided already, and recomputing on mount is the hydration flash.

The resolution order, lowest priority first, is the fork's `theme.defaultMode`, then the OS
(`prefers-color-scheme`), then the visitor's persisted choice. The persisted value is a
**preference** (`"light"`, `"dark"` or `"system"`), not a mode, and lives under the `wallow-theme`
key in `localStorage` — `"system"` is the default and has to remain reachable, which is why
`ThemeToggle` cycles three states instead of toggling two. Anything else in that key (junk left by
another app on the same origin, or a storage that throws under a blocked-cookies policy) resolves as
"no preference" and hands the decision one level down.

### Scoping Dark Mode

**The mode class only works on `document.documentElement`.** Wrapping a subtree in
`<div className="dark">` is vacuous — it compiles, it renders, and it paints the **light** palette.

The reason is CSS custom-property substitution timing. The emitted `.dark` block rebinds the **raw**
variables (`--sidebar`, `--background`, …), while Tailwind's `@theme` declares the **token**
(`--color-sidebar: var(--sidebar, …)`) on `:root` alone. A `var()` inside a custom property is
substituted at computed-value time **on the declaring element**, so a descendant `.dark` rebinds the
raw variable long after the token above it has already computed its light value — and that computed
value is what inherits down to your utilities. Measured against the real fork theme, `bg-sidebar`
renders `rgb(40, 21, 12)` under a `.dark` wrapper and under a `.light` wrapper alike, and only
becomes `rgb(35, 17, 8)` with `.dark` on the document element.

So a spec or a story that needs to render or assert a scheme must stamp the class on
`document.documentElement` and clean up after itself — a shared document means leakage between cases
is the thing to design around. There is no wrapper-scoped shortcut.

The worked example is the component catalog's `packages/ui/.storybook/scheme-decorators.tsx`: a
`lightScheme`/`darkScheme` Storybook decorator pair that adds the class in a layout effect and
removes it on unmount, with each scheme-scoped story asserting the palette it actually paints. That
second half is the part worth copying — a scheme is invisible in a class string, so only a measured
colour can tell a working scope from a vacuous one.

## Authentication

Wallow uses OpenIddict as its OIDC provider, hosted in `Wallow.Api` (wired up in
`Wallow.Identity.Infrastructure`). `apps/wallow-auth` provides the authentication UI (login,
register, password reset, consent) and serves the OIDC endpoints on its own origin by
same-origin proxying them to the API. `apps/wallow-web` authenticates users via OpenID Connect
through its BFF server.

### OIDC Endpoints (Wallow.Api)

| Endpoint             | Method   | Purpose                  |
| -------------------- | -------- | ------------------------ |
| `/connect/authorize` | GET      | Start authorization      |
| `/connect/token`     | POST     | Exchange code for tokens |
| `/connect/logout`    | GET/POST | End session              |
| `/connect/userinfo`  | GET/POST | Get user profile claims  |

### Pre-Registered Dev Clients

[The development seed](https://github.com/bc-solutions-coder/wallow/blob/main/api/seed.json)
defines each client's redirect URIs, approved scopes and organization binding.
Use the [developer guide](../getting-started/developer-guide.md#start-the-frontends)
for Web's local BFF settings. The scopes requested by a client can be a subset of
the scopes the seed allows.

- `wallow-web-client` is a confidential first-party client. It skips consent.
  The development administrator's organization membership comes from the admin seed.
- `bff-example-client` is a confidential third-party client bound to the seeded
  Wallow organization. The [external login journey](testing-e2e.md) runs the
  minimal app as the `bff-example` service and exercises consent.
- For a separate, unattended client, see [service accounts](../api/service-accounts.md).

## React Readiness

Both apps stamp `[data-app-ready='true']` on the document once React hydration completes (emitted
by `src/shared/components/ready-indicator.tsx`). E2E tests wait for this marker before interacting with
the page.

## Fork Adaptation

See [branding](../getting-started/configuration.md#branding) for the settings
and the [fork guide](../getting-started/fork-guide.md#merge-driver-setup)
for how to reconcile changes from upstream.

## API Documentation

See [local services](../getting-started/developer-guide.md#local-services) for
the Scalar UI. The OpenAPI document is at `/openapi/v1.json` on the development API.
