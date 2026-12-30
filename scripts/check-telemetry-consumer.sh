#!/usr/bin/env bash
# Exercise the packed package from an isolated consumer on the disposable observability network.
set -euo pipefail
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
consumer_dir="$(mktemp -d)"
trap 'rm -rf "$consumer_dir"' EXIT
source "$repo_root/scripts/ci/install-telemetry.sh"
install_telemetry server "$@"
cp "$repo_root/scripts/telemetry-consumer.mjs" consumer.mjs
proof_dir="${OBSERVABILITY_PROOF_DIR:-$repo_root/docker/observability}"
./node_modules/.bin/tsc --allowJs --checkJs --noEmit --strict \
  --module nodenext --moduleResolution nodenext --target es2023 --types node consumer.mjs
cd "$repo_root/docker"
docker run --rm --env-file "$proof_dir/gateway.local" \
  --network "${OBSERVABILITY_PROOF_NETWORK:-wallow-245-proof_storage}" \
  --mount "type=bind,source=$consumer_dir,target=/consumer,readonly" \
  --workdir /consumer node:24-alpine node consumer.mjs
