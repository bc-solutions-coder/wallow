#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
# Explicit allowlist. Never include operator configuration, data or backups.
extra=()
if [[ ${2:-} == --with-image-lock ]]; then
  [[ $GITHUB_SHA =~ ^[0-9a-f]{40}$ ]]
  temp=$(mktemp -d)
  trap 'rm -f "$temp/scripts/images.lock"; rmdir "$temp/scripts" "$temp"' EXIT
  mkdir "$temp/scripts"
  {
    echo "$GITHUB_SHA"
    app=$(sha256sum < .ci-artifacts/images-app/images.tar.gz)
    infra=$(sha256sum < .ci-artifacts/images-infra/images.tar.gz)
    echo "${app%% *} ${infra%% *}"
    jq -r '.images[] | select(.bundle != "docs") | ["ghcr.io/bc-solutions-coder/wallow"+.repository_suffix, .tags["linux/amd64"], .tags["linux/arm64"]] | @tsv' .github/ci/publication.json
  } > "$temp/scripts/images.lock"
  extra=(-C "$temp" scripts/images.lock)
fi
tar --mode=a+rX -czf "${1:-wallow-deploy.tar.gz}" wallow scripts/prod-secrets.sh scripts/import-images.sh \
  docker/docker-compose.production.yml docker/docker-compose.pangolin.yml \
  docker/compose.notifications.yml \
  docker/docker-compose.notification-gateway.yml docker/.env.notification-gateway.example \
  scripts/gateway/{gateway.py,gunicorn.conf.py,check_runtime.py,README.md} \
  scripts/provision_apprise_push.py scripts/provision_apprise_push.md \
  scripts/notifications/{archive.sh,inventory.sql,flows.csv,guard.sql,quarantine.sql,README.md,privacy.md,routes.example.json} \
  scripts/notifications/{release.py,release.example.json,acceptance.md} \
  docker/compose.disabled.yml docker/compose.centralized.yml docker/compose.bundled.yml \
  docker/alloy/no-headers.json docker/grafana/provisioning/dashboards/dashboards.yml \
  docker/grafana/dashboards/{aspnetcore-otel,dotnet-runtime,module-overview,slo-monitoring}.json \
  docker/.env.production.example docker/.env.pangolin.example docker/seed.production.json \
  docker/caddy/Caddyfile.production docker/caddy/Caddyfile.example docker/alloy/config.alloy \
  docs/operations/deployment.md docs/operations/ci-publication.md docs/operations/reverse-proxy.md "${extra[@]}"
