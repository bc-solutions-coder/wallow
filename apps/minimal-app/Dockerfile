# Containerized minimal-app — the external relying-party example the .NET E2E
# harness runs as its `bff-example` service (docker/docker-compose.test.yml).
#
# IMPORTANT: the build context is the repo root (compose sets `context: ..`) so
# this Dockerfile builds against the pnpm workspace. The example depends on
# @bc-solutions-coder/sdk via `workspace:*`, which pnpm resolves locally from
# packages/sdk — never from a registry — so packages/sdk and apps/minimal-app
# must both be present inside the image. An external fork consuming the
# PUBLISHED SDK would instead copy only its own app and let `pnpm install` pull
# @bc-solutions-coder/sdk from GitHub Packages via a build secret
# (docs/integrations/typescript-sdk.md).
#
# Two stages, same shape as apps/wallow-web/Dockerfile: the `build` stage is
# pinned to $BUILDPLATFORM so `pnpm install` and `vite build` run natively even
# when the target image is another architecture (Vite 8's rolldown/oxc deadlock
# under QEMU); only runtime cleanup uses QEMU when cross-building.

# Node 24 matches the repo's .nvmrc; corepack pins pnpm from the root
# package.json `packageManager` field.
FROM --platform=$BUILDPLATFORM node:24.24.0-slim AS build

RUN corepack enable
WORKDIR /repo

# Keep the same dependency layer across all three Node builds. --parents
# preserves pnpm's workspace layout without a layer per package or a manual
# list of transitive workspace dependencies.
COPY --parents package.json pnpm-workspace.yaml pnpm-lock.yaml .pnpmfile.mjs .npmrc tsconfig.base.json tsconfig.build.base.json packages/*/package.json apps/*/package.json ./

# Corepack and pnpm both need the proxy during install. Keep private CA
# material in an optional BuildKit secret, outside the image and build context.
RUN --mount=type=secret,id=proxy_ca \
    if [ -f /run/secrets/proxy_ca ]; then export NODE_EXTRA_CA_CERTS=/run/secrets/proxy_ca; fi && \
    NODE_USE_ENV_PROXY=1 pnpm install --frozen-lockfile

# Workspace exports resolve to source, including styles/branding.json.
COPY --parents packages apps/minimal-app ./

# One build emits BOTH environments into .output/: .output/server/index.mjs is
# the entrypoint below and .output/public holds the client bundle.
RUN pnpm --filter @bc-solutions-coder/example-minimal-app build

# Runtime stage — built for the TARGET platform. Nitro's node-server preset
# bundles every runtime dependency into .output/server, so the bundle is the
# whole app.
FROM node:24.24.0-slim

# The bundled server needs Node only; remove unused package managers and their dependencies.
RUN rm -rf /usr/local/lib/node_modules/npm /usr/local/lib/node_modules/corepack /opt/yarn-* \
    /usr/local/bin/npm /usr/local/bin/npx /usr/local/bin/corepack \
    /usr/local/bin/yarn /usr/local/bin/yarnpkg /usr/local/bin/pnpm /usr/local/bin/pnpx

WORKDIR /repo/apps/minimal-app

COPY --from=build /repo/apps/minimal-app/.output ./.output

# 3010 is this app's port (vite.config.ts DEFAULT_PORT). The nitro server reads
# PORT at boot, so this is what it binds.
EXPOSE 3010
ENV PORT=3010

# Exec'd directly rather than through `pnpm start` so it is PID 1 and receives
# the container's stop signal itself.
CMD ["node", ".output/server/index.mjs"]
