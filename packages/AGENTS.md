# Working on shared packages

Start with the [package index](README.md) and the affected package's README and export map.
Run commands from the repository root. For example, use `pnpm --filter ./packages/forms typecheck`
and `pnpm --filter ./packages/forms test`. Check the package's scripts first. The config
package only typechecks. Use `pnpm check` for the full workspace.

## Build and public API

- Workspace exports resolve to source. Check [the publication catalog](../.github/ci/publication.json)
  before assuming an external consumer can install a package. Build before running
  `pnpm check:exports`. See [the script](../scripts/check-exports.sh) for covered packages.
- Keep the [Vite presets](config/README.md) free of app plugins. Vite loads them before
  other packages build. For explicit subpath lists, update `exports`, `publishConfig.exports`,
  Vite entries and `tsconfig.build.json` together where present.
- Keep `utils` and `api-errors` independent of host globals. Pass environment values into
  `env` helpers at call time. Trusted proxy handling belongs in `sdk/server/forwarded`.
  Keep Node built-ins out of browser logger code. The [lint plugin](lint/README.md)
  checks the server-helper filename list.

## SDK and data

- Keep the SDK's passthrough and service entries independent of the BFF handlers.
  Preserve the web-standard Request/Response interface and request-scoped clients.
  Route locally generated problems through `sdk/src/server/problem.ts`. For failures
  crossing bundle boundaries, use `isApiFailure` from [api-errors](api-errors/README.md).
- After an API contract change, run the following with the local API running. Review
  `sdk/openapi/v1.json` and both packages' `src/generated` diffs together. Change the
  source contract or generator to fix output. `pnpm check:generated` regenerates both
  trees from the snapshot and compares them with the Git index.

```bash
WALLOW_OPENAPI_URL=http://localhost:5001/openapi/v1.json pnpm --filter @bc-solutions-coder/sdk exec tsx scripts/generate.ts
pnpm --filter @bc-solutions-coder/api-errors generate
```

- Preserve the [query facade](query/README.md) exports by identity. In [auth](auth/README.md),
  use the generated current-user key. Only a 401 means anonymous. Role matching ignores
  case and permission matching preserves it.
- In [forms](forms/README.md), share one set of hook contexts. Keep schema validation in
  `onDynamic` with `revalidateLogic()` and clear previous server errors before validation.

## Components and tests

- Use semantic tokens from [styles](styles/README.md). Scan both TSX and recipe files.
  Composed UI components can reuse existing recipes. Update `ui/src/index.test.ts` with
  the root barrel and keep recipe exports on component subpaths.
- Keep [navigation](navigation/README.md) on one shared store. Use UI component subpaths.
  The app supplies authorization checks, destinations and sign-out.
- Follow the [testing preset](testing/README.md) for Node and Chromium. Keep browser-only
  imports out of Vitest configs. The UI package loads Tailwind in the Storybook project.
  For layout checks in other packages, supply the theme plugin and local Tailwind entry.
- Put reusable Vitest helpers in `testing`. Assert behavior and import resolved configs.
  Avoid matching application source or documentation strings. The root
  [oxlint overrides](../.oxlintrc.json) name the test files allowed to import `node:fs`
  for tool output, artifacts and runtime identity.
- Run `pnpm lint` and `pnpm lint:tests` with nested config discovery. For rule changes,
  add positive and negative fixtures and run `pnpm --filter ./packages/lint test`.
