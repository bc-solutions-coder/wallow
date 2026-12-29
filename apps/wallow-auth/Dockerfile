# Containerized wallow-auth SSR + reverse-proxy host for the .NET E2E harness
# (docker/docker-compose.test.yml -> wallow-auth service).
#
# IMPORTANT: the build context is the repo root (compose sets `context: ..`)
# so this Dockerfile builds against the pnpm workspace. The app depends on
# @bc-solutions-coder/sdk via `workspace:*`, which pnpm resolves locally from
# packages/sdk — never from a registry — so the on-disk layout packages/sdk
# (SDK) and apps/wallow-auth (app) must be preserved inside the image.
#
# Two stages. The `build` stage is pinned to $BUILDPLATFORM so `pnpm install`
# and `vite build` always run NATIVELY on the machine doing the build, even when
# the target image is another architecture (CI cross-builds linux/arm64 on an
# amd64 runner). Vite 8's rolldown/oxc are multi-threaded native binaries, and
# running them under QEMU user-mode emulation deadlocked this app's build
# intermittently — a job that takes ~2 minutes natively sat silent for over an
# hour until the run was cancelled. The bundle Vite emits is platform-independent,
# so nothing is lost by building it on the host arch. Only the tiny runtime
# stage below is built for $TARGETPLATFORM; its cleanup uses QEMU when cross-building.
#
# The build stage needs the full workspace install (vite, nitro and the workspace
# packages are all devDeps of something), so there is no prod-deps-only split —
# the runtime stage copies just the self-contained `.output/` bundle.

# Node 24 matches the repo's .nvmrc; corepack ships with the image and pins
# pnpm from the root package.json `packageManager` field (pnpm@11.24.0).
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
COPY --parents packages apps/wallow-auth ./

# The URL prefix this image serves under, empty by default (root-mounted, the
# behavior every existing stack expects); a path-based ingress builds with
# `--build-arg AUTH_BASE_PATH=/auth`. It is a BUILD input and not a runtime ENV
# because `vite build` bakes it into every emitted asset URL — a container
# started with a different value would still serve HTML pointing at the prefix it
# was built with. Vite reads process.env, which sees the ENV and not the ARG, so
# the promotion below is what actually carries it into the build.
ARG AUTH_BASE_PATH=""
ENV AUTH_BASE_PATH=${AUTH_BASE_PATH}

# Only the app builds — no `pnpm --filter './packages/*' build` first. In-repo,
# every @bc-solutions-coder/* exports map points at the package's src/, so the
# app's `vite build` compiles workspace package source directly; nothing
# resolves through dist/. That one build emits BOTH environments into .output/:
# .output/server/index.mjs is the entrypoint below and .output/public holds the
# client bundle and brand assets it serves. .output/ is gitignored, so it never
# arrives via the build context — it only exists if built here.
RUN pnpm --filter @bc-solutions-coder/wallow-auth build

# Runtime stage — built for the TARGET platform. Nitro's node-server preset
# bundles every runtime dependency into .output/server (_chunks/, _libs/; no
# node_modules/ and no native .node addons), so the bundle is the whole app and
# nothing from the workspace install is needed at runtime.
FROM node:24.24.0-slim

# The bundled server needs Node only; remove unused package managers and their dependencies.
RUN rm -rf /usr/local/lib/node_modules/npm /usr/local/lib/node_modules/corepack /opt/yarn-* \
    /usr/local/bin/npm /usr/local/bin/npx /usr/local/bin/corepack \
    /usr/local/bin/yarn /usr/local/bin/yarnpkg /usr/local/bin/pnpm /usr/local/bin/pnpx

WORKDIR /repo/apps/wallow-auth

COPY --from=build /repo/apps/wallow-auth/.output ./.output

# 3002 is wallow-auth's port (vite.config.ts DEFAULT_PORT); wallow-web uses 3000.
# The nitro server reads PORT at boot, so this is what it binds.
EXPOSE 3002
ENV PORT=3002

# The nitro server bundle, exec'd directly rather than through `pnpm start` so
# it is PID 1 and receives the container's stop signal itself.
CMD ["node", ".output/server/index.mjs"]
