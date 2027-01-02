# syntax=docker/dockerfile:1.9-labs
FROM node:24.24.0-alpine AS theme
WORKDIR /build
COPY packages/styles/branding.json scripts/generate-docs-theme.mjs ./
RUN node generate-docs-theme.mjs && \
    mv docfx/templates/wallow/public/main.css /main.css

FROM mcr.microsoft.com/dotnet/sdk:11.0-alpine AS build
WORKDIR /build
COPY api/global.json ./
COPY --parents api/global.json api/Directory.Build.props api/Directory.Build.targets api/Directory.Packages.props \
    api/Wallow.slnx api/vendor/finbuckle/ tests/observability/ api/src/ api/tests/Directory.Build.props api/tests/**/*.csproj \
    .config/ .nvmrc package.json pnpm-lock.yaml apps/*/package.json packages/*/package.json \
    docker/docker-compose.yml scripts/docs-stack/*.cs scripts/docs-stack/*.csproj \
    scripts/docs-stack/*.props scripts/docs-stack/*.sh docs/ docfx.json docfx/ ./
# Grpc.Tools bundles a glibc-linked protoc for the OpenTelemetry schemas.
RUN --mount=type=cache,id=wallow-docs-nuget,target=/root/.nuget/packages \
    --mount=type=bind,from=theme,source=/main.css,target=/build/docfx/templates/wallow/public/main.css \
    apk add --no-cache gcompat && \
    dotnet restore api/Wallow.slnx && dotnet tool restore && \
    sh scripts/docs-stack/generate.sh && dotnet docfx docfx.json

FROM nginx:alpine
RUN apk upgrade --no-cache
COPY docker/docs/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /build/.docfx/_site /usr/share/nginx/html
EXPOSE 80
