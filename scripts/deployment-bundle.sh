#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
# Explicit allowlist. Never include operator configuration, data or backups.
tar -czf "${1:-wallow-deploy.tar.gz}" wallow scripts/prod-secrets.sh \
  docker/docker-compose.production.yml docker/docker-compose.pangolin.yml \
  docker/.env.production.example docker/.env.pangolin.example docker/seed.production.json \
  docker/caddy/Caddyfile.production docker/caddy/Caddyfile.example docker/alloy/config.alloy \
  docs/operations/deployment.md docs/operations/ci-publication.md docs/operations/reverse-proxy.md
