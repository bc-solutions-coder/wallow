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
dc() { (cd docker && docker compose --env-file .env.production "$@"); }
docker run --rm --network none -e WALLOW_SITE=https://demo.example.org -v "$work/docker/caddy/Caddyfile.production:/etc/caddy/Caddyfile:ro" caddy:2.11.9-alpine caddy validate --config /etc/caddy/Caddyfile
AUTH_BASE_PATH= VERSION=1.0.0 dc --profile pangolin config --images > tunnel
grep -q 'wallow-auth:1.0.0$' tunnel
python3 "$repo/scripts/ci/observability-compose.py"
if [[ ${1:-} == --config-only ]]; then exit 0; fi
[[ ${GITHUB_ACTIONS:-} == true ]] || { echo 'Use --config-only outside a disposable CI runner.' >&2; exit 1; }
sed -i 's/^WALLOW_EDGE=.*/WALLOW_EDGE=external/' docker/.env.production
./wallow import "$repo/.ci-artifacts/images-app/images.tar.gz" "$repo/.ci-artifacts/images-infra/images.tar.gz"
python3 "$repo/scripts/test-notification-deployment.py" --version "sha-$GITHUB_SHA"
# Alias the same candidate for the update transition.
while read -r target _; do
  docker tag "$target:sha-$GITHUB_SHA" "$target:0.0.2"
done < <(tail -n +3 scripts/images.lock)
cleanup() {
  if [[ $? != 0 ]]; then
    dc logs --tail 80 wallow-seeder wallow-migrations wallow-api wallow-auth wallow-web | grep -Eio "[[:alnum:]_.]+Exception|permission denied|no such file or directory" | sort -u || true
  fi
  dc ps -a
  if [[ -n ${collector_id:-} ]]; then docker container rm --force "$collector_id" >/dev/null; fi
  (cd docker && docker compose --env-file .env.production -f docker-compose.production.yml -f compose.bundled.yml stop grafana-lgtm alloy) || true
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
if ./wallow rollback --schema-compatible; then echo "Unpaused rollback was allowed" >&2; exit 1; fi
sed -i "s/^NOTIFICATIONS_SEND_PAUSED=.*/NOTIFICATIONS_SEND_PAUSED=true/" docker/.env.production
./wallow rollback --schema-compatible
grep -qx "VERSION=sha-$GITHUB_SHA" docker/.env.production
dc exec -T valkey sh -c 'valkey-cli -a "$1" get deploy-test' sh "$(sed -n 's/^VALKEY_PASSWORD=//p' docker/.env.production)" | grep -qx preserved
curl -fsS http://127.0.0.1:8082/health


# Same-tag switches on a disposable runner. No application rebuild or volume removal between modes.
export OTEL_TRACES_SAMPLER_ARG=1
apps=(wallow-api wallow-web wallow-auth)
set_mode() {
  sed -i "s/^OBSERVABILITY_MODE=.*/OBSERVABILITY_MODE=$1/" docker/.env.production
  ./wallow check >/dev/null
  dc up --no-build -d --wait --no-deps "${apps[@]}"
}
exercise_apps() {
  curl -sS -o /dev/null http://127.0.0.1:8080/api/telemetry-smoke
  curl -sS -o /dev/null http://127.0.0.1:8081/auth/telemetry-smoke
  curl -sS -o /dev/null http://127.0.0.1:8082/telemetry-smoke
}
sed -i 's/^OBSERVABILITY_MODE=.*/OBSERVABILITY_MODE=bundled/' docker/.env.production
dc up -d --no-deps --wait grafana-lgtm alloy
set_mode bundled
exercise_apps
python3 "$repo/scripts/ci/observability-switch.py" bundled
# This private receiver requires a different random authorization header from each service.
# Use the released Node image itself so this test does not need another published artifact.
mkdir -p docker/otlp-secrets
for service in api auth web; do
  printf '{"Authorization":"Bearer %s"}' "$(openssl rand -hex 24)" >"docker/otlp-secrets/$service.json"
  chmod 644 "docker/otlp-secrets/$service.json"
  sed -i "s|^${service^^}_OTLP_HEADERS_FILE=.*|${service^^}_OTLP_HEADERS_FILE=./otlp-secrets/$service.json|" docker/.env.production
done
web_id=$(dc ps -q wallow-web)
network=$(docker inspect -f '{{range $name, $_ := .NetworkSettings.Networks}}{{$name}}{{end}}' "$web_id")
collector_id=$(docker run -d --network "$network" --network-alias smoke-collector \
  -v "$work/docker/otlp-secrets:/keys:ro" -v "$repo/scripts/ci/observability-receiver.mjs:/receiver.mjs:ro" \
  --entrypoint node "$(docker inspect -f '{{.Config.Image}}' "$web_id")" /receiver.mjs)
sed -i -e 's|^OTEL_EXPORTER_OTLP_ENDPOINT=.*|OTEL_EXPORTER_OTLP_ENDPOINT=http://smoke-collector:4318|' \
  -e 's/^WALLOW_OTLP_ALLOW_HTTP=.*/WALLOW_OTLP_ALLOW_HTTP=true/' docker/.env.production
set_mode centralized
exercise_apps
python3 "$repo/scripts/ci/observability-switch.py" centralized "$collector_id"
(cd docker && docker compose --env-file .env.production -f docker-compose.production.yml -f compose.bundled.yml stop alloy grafana-lgtm)
set_mode disabled
before=$(docker logs "$collector_id" | wc -l)
exercise_apps
sleep 15
[[ $(docker logs "$collector_id" | wc -l) == "$before" ]]
