#!/usr/bin/env bash
# Use the same dual-architecture artifacts as E2E, without publishing any tag.
set -euo pipefail
repo=$(cd "$(dirname "$0")/../.." && pwd)
cd "$repo"
work=$(mktemp -d)
project="wallowcheck${RANDOM}$$"
if [[ ${1:-} == --config-only ]]; then
  scripts/deployment-bundle.sh "$work/bundle.tgz"
else
  cp wallow-deploy.tar.gz "$work/bundle.tgz"
fi
cd "$work"
tar xzf bundle.tgz
[[ ! -e docker/.env.production && ! -e docker/.wallow ]]
./wallow init demo.example.org
[[ $(stat -c %a docker/seed.local.json) == 644 && $(stat -c %a docker/.env.production) == 600 ]]
if ./wallow init other.example.org || ./wallow check latest || ./wallow check 1.0.0; then
  echo "Bootstrap or preflight accepted unsafe input" >&2; exit 1
fi
sed -i -e "s/^COMPOSE_PROJECT_NAME=.*/COMPOSE_PROJECT_NAME=$project/" \
  -e "s/^SMTP_PASSWORD=.*/SMTP_PASSWORD=$(openssl rand -hex 24)/" \
  -e 's/^SMTP_HOST=.*/SMTP_HOST=mail.invalid/' docker/.env.production
./wallow check 1.0.0 > direct
grep -q 'wallow-auth-path:1.0.0$' direct
grep -q '^caddy:' direct
dc() { docker compose --env-file docker/.env.production -f docker/docker-compose.production.yml "$@"; }
docker run --rm --network none -e WALLOW_SITE=https://demo.example.org -v "$work/docker/caddy/Caddyfile.production:/etc/caddy/Caddyfile:ro" caddy:2.11.9-alpine caddy validate --config /etc/caddy/Caddyfile
AUTH_BASE_PATH= VERSION=1.0.0 dc --profile pangolin config --images > tunnel
grep -q 'wallow-auth:1.0.0$' tunnel
if [[ ${1:-} == --config-only ]]; then exit 0; fi
[[ ${GITHUB_ACTIONS:-} == true ]] || { echo 'Use --config-only outside a disposable CI runner.' >&2; exit 1; }
sed -i 's/^WALLOW_EDGE=.*/WALLOW_EDGE=external/' docker/.env.production
./wallow import "$repo/.ci-artifacts/images-app/images.tar.gz" "$repo/.ci-artifacts/images-infra/images.tar.gz"
# Alias the same candidate for the update transition.
while read -r target _; do
  docker tag "$target:sha-$GITHUB_SHA" "$target:0.0.2"
done < <(tail -n +3 scripts/images.lock)
cleanup() {
  if [[ $? != 0 ]]; then
    dc logs --tail 80 wallow-seeder wallow-migrations wallow-api wallow-auth wallow-web | grep -Eio "[[:alnum:]_.]+Exception|permission denied|no such file or directory" | sort -u || true
  fi
  dc ps -a
  dc -p "$project" down --volumes --remove-orphans
}
trap cleanup EXIT
./wallow install "sha-$GITHUB_SHA"
curl -fsS http://127.0.0.1:8081/auth/health
curl -fsS http://127.0.0.1:8082/health
dc exec -T valkey sh -c 'valkey-cli -a "$1" set deploy-test preserved' sh "$(sed -n 's/^VALKEY_PASSWORD=//p' docker/.env.production)"
./wallow update 0.0.2
grep -qx 'VERSION=0.0.2' docker/.env.production
test -f docker/.wallow/backups/*/COMPLETE
test -s docker/.wallow/backups/*/"${project}_postgres_data.tar.gz"
./wallow rollback --schema-compatible
grep -qx "VERSION=sha-$GITHUB_SHA" docker/.env.production
dc exec -T valkey sh -c 'valkey-cli -a "$1" get deploy-test' sh "$(sed -n 's/^VALKEY_PASSWORD=//p' docker/.env.production)" | grep -qx preserved
curl -fsS http://127.0.0.1:8082/health
