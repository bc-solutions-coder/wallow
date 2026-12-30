# fork-smoke scaffold

The scratch TanStack Start app `../fork-smoke.sh` builds. It is a **template**,
never built where it sits: the script copies it outside the repo, drops the
packed `@bc-solutions-coder/sdk` and `@bc-solutions-coder/styles` tarballs
(plus `api-errors` and `env`, which those two depend on) into `vendor/`, and
installs from there — so the app consumes the packages the way a
fork consumes the published ones, not through a workspace symlink.

Run `./scripts/fork-smoke.sh` from the repository root. In CI, the
[JS validation workflow](../../.github/workflows/js.yml) runs it in the
`Verify fork consumer` step using the tarballs packed earlier in the job.

After building the app, the script runs `tsc --noEmit`. The
[SDK type fixture](src/sdk-types.ts) re-exports the required browser and server
types from their public package paths. A missing declaration fails the check
even when the runtime JavaScript still loads.

Every route here earns its place by pulling in one export subpath the tarballs
declare, so a broken `exports` map fails the build:

| File                    | Subpath under test                            |
| ----------------------- | --------------------------------------------- |
| `src/start.ts`          | `@bc-solutions-coder/sdk`                     |
| `src/routes/index.tsx`  | `.../sdk/query`                               |
| `src/routes/health.ts`  | `.../sdk/server`                              |
| `src/routes/v1/$.ts`    | `.../sdk/server/passthrough`                  |
| `src/routes/__root.tsx` | `@bc-solutions-coder/styles`                  |
| `vite.config.ts`        | `.../styles/vite` (and `./assets` through it) |
| `src/styles.css`        | `.../styles/styles.css`                       |

Keep this app dependent on those two packages only; the workspace packages
they depend on are pinned to their tarballs by `pnpm-workspace.yaml`
overrides, not listed here. Reaching for
`@bc-solutions-coder/ui`, `query` or `testing` would mean packing them too,
and the smoke stops being about the SDK surface.

## Why this directory has its own `.oxlintrc.json`

`@bc-solutions-coder/query` is private and unpublished, so the facade the root
config funnels every `@tanstack/react-query` import through is genuinely
unresolvable out here — `src/router.tsx` has to construct its `QueryClient` from
the real package. oxlint has no per-name partial disable, so the nested config
**re-declares** `no-restricted-imports` with the root's paths minus the
`@tanstack/react-query` entry, exactly as the facade's own exemption is written.
Switching the rule `"off"` instead would reopen all four bans and both pattern
groups for the whole template, silencing precisely the SDK-exports regressions
this app exists to catch.

That reasoning, and the fact that the file's `extends` is what carries the root's
plugins and categories down here, now live inline in the config itself as `//`
comments — oxlint parses config as JSONC, and the one reader that reads it back
(`packages/sdk/src/oxlint-guardrails.test.ts`) strips line comments before
parsing.
