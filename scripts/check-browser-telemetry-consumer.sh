#!/usr/bin/env bash
set -euo pipefail
repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
consumer_dir="$(mktemp -d)"
container="wallow-browser-proof-$$"
cleanup() {
  for pid in "${app_pid:-}" "${replica_pid:-}"; do
    if [[ -n $pid ]]; then kill "$pid" 2>/dev/null || true; wait "$pid" || true; fi
  done
  touch "$consumer_dir/stop"
  if [[ -n "${proof_pid:-}" ]]; then wait "$proof_pid" || true; fi
  (cd "$repo_root/docker" && docker rm -f "$container-control" "$container-grafana" >/dev/null 2>&1) || true
  rm -rf "$consumer_dir"
}
trap cleanup EXIT
source "$repo_root/scripts/ci/install-telemetry.sh"
install_telemetry browser "$@"
cp "$repo_root/scripts/browser-telemetry-consumer.mjs" consumer.mjs
proof_dir="${OBSERVABILITY_PROOF_DIR:-$repo_root/docker/observability}"
ports="$(python3 - <<'PY'
import socket
with socket.socket() as a, socket.socket() as b, socket.socket() as c, socket.socket() as d, socket.socket() as e:
    a.bind(('127.0.0.1', 0)); b.bind(('127.0.0.1', 0)); c.bind(('127.0.0.1', 0)); d.bind(('127.0.0.1', 0)); e.bind(('127.0.0.1', 0))
    print(a.getsockname()[1], b.getsockname()[1], c.getsockname()[1], d.getsockname()[1], e.getsockname()[1])
PY
)"
read -r app_port other_port control_port api_port grafana_port <<< "$ports"
export PUBLIC_ORIGIN="http://127.0.0.1:$app_port"
export GRAFANA_ORIGIN="http://127.0.0.1:$grafana_port"
export OTHER_ORIGIN="http://127.0.0.1:$other_port"
cd "$repo_root/docker"
docker create --name "$container-control" --network bridge -p "127.0.0.1:$control_port:8080" \
  node:24-alpine node --input-type=module -e '
  import { createServer } from "node:http";
  createServer(async (incoming, outgoing) => {
    try {
      const chunks = []; for await (const chunk of incoming) chunks.push(chunk);
      const ingest = /^\/v1\/(logs|traces|metrics)$/.test(incoming.url) || incoming.url === "/faro";
      const base = incoming.url.startsWith("/loki/api/v1/query_range?") ? "http://loki:3100"
        : incoming.url.startsWith("/api/traces/") ? "http://tempo:3200"
        : ingest ? "http://gateway:8080" : "http://gateway:8081";
      const url = new URL(incoming.url, base);
      if (url.origin !== base) return outgoing.writeHead(400).end();
      const response = await fetch(url, {
        method: incoming.method,
        headers: {
          ...(incoming.headers.authorization && { authorization: incoming.headers.authorization }),
          "content-type": ingest ? incoming.headers["content-type"] : "application/json",
          ...(incoming.headers["content-encoding"] && { "content-encoding": incoming.headers["content-encoding"] }),
          "x-wallow-environment": incoming.headers["x-wallow-environment"] ?? "test",
          "x-wallow-release": incoming.headers["x-wallow-release"] ?? "unknown"
        },
        body: ["GET", "HEAD"].includes(incoming.method) ? undefined : Buffer.concat(chunks),
        signal: AbortSignal.timeout(6000), redirect: "error"
      });
      const reply = Buffer.from(await response.arrayBuffer());
      process.stderr.write(`gateway response ${url.pathname} ${response.status}\n`);
      for (const name of ["content-type", "retry-after"]) {
        if (response.headers.has(name)) outgoing.setHeader(name, response.headers.get(name));
      }
      outgoing.writeHead(response.status).end(reply);
    } catch (error) { process.stderr.write(`${error.name}: ${error.message}\n`); outgoing.writeHead(503).end(); }
  }).listen(8080, "0.0.0.0");' >/dev/null
docker network connect "${OBSERVABILITY_PROOF_NETWORK:-wallow-245-proof_storage}" "$container-control"
docker start "$container-control" >/dev/null
cd "$repo_root"
export PROOF_CONTROL_URL="http://127.0.0.1:$control_port"
dotnet build api/tools/Wallow.ObservabilityProof/Wallow.ObservabilityProof.csproj --verbosity quiet
PROOF_API_ROOT="$repo_root/api/src/Wallow.Api" PROOF_CONFIGURATION="$consumer_dir/configuration.json" \
  PROOF_API_PORT="$api_port" PROOF_STOP_FILE="$consumer_dir/stop" \
  PROOF_MANAGEMENT_FILE="$proof_dir/gateway.local" \
  dotnet run --no-build --no-launch-profile --project api/tools/Wallow.ObservabilityProof/Wallow.ObservabilityProof.csproj > "$consumer_dir/registration.log" 2>&1 &
proof_pid=$!
for attempt in {1..120}; do
  if [[ -s "$consumer_dir/configuration.json" ]]; then break; fi
  if ! kill -0 "$proof_pid" 2>/dev/null; then echo "Registration fixture did not become ready" >&2; exit 1; fi
  sleep 1
done
if [[ ! -s "$consumer_dir/configuration.json" ]]; then echo "Registration fixture did not become ready" >&2; exit 1; fi
cd "$repo_root/docker"
if [[ ${PROOF_DISABLED:-0} == 1 ]]; then
  [[ ${PROOF_STRESS:-0} == 1 && ${PROOF_BROWSER:-1} == 0 ]] || { echo "Use disabled with server-only stress"; exit 1; }
  export OTEL_SDK_DISABLED=true
else
  export OTEL_SDK_DISABLED=false
fi
# Kestrel and both consumers bind loopback. Linux runners do not route
# host.docker.internal to a host process listening on localhost.
node "$consumer_dir/consumer.mjs" &
app_pid=$!
curl -fsS --retry 20 --retry-connrefused --retry-delay 1 "$PUBLIC_ORIGIN" >/dev/null
docker create --name "$container-grafana" --network bridge -p "127.0.0.1:$grafana_port:8080" \
  --env-file "$proof_dir/grafana.local" node:24-alpine node --input-type=module -e '
  import { createServer } from "node:http";
  const authorization = "Basic " + Buffer.from(process.env.GF_SECURITY_ADMIN_USER + ":" + process.env.GF_SECURITY_ADMIN_PASSWORD).toString("base64");
  createServer(async (incoming, outgoing) => {
    try {
      const chunks = []; for await (const chunk of incoming) chunks.push(chunk);
      const url = new URL(incoming.url, "http://grafana:3000");
      if (url.origin !== "http://grafana:3000") return outgoing.writeHead(400).end();
      const response = await fetch(url, {
        method: incoming.method, headers: { authorization, "content-type": incoming.headers["content-type"] ?? "application/json" },
        body: ["GET", "HEAD"].includes(incoming.method) ? undefined : Buffer.concat(chunks), redirect: "manual"
      });
      outgoing.writeHead(response.status, { "content-type": response.headers.get("content-type") ?? "text/plain" });
      outgoing.end(Buffer.from(await response.arrayBuffer()));
    } catch { outgoing.writeHead(503).end(); }
  }).listen(8080, "0.0.0.0");' >/dev/null
docker network connect "${OBSERVABILITY_PROOF_NETWORK:-wallow-245-proof_storage}" "$container-grafana"
docker start "$container-grafana" >/dev/null
cd "$repo_root"
if [[ ${PROOF_DISABLED:-0} != 1 ]]; then
  node packages/telemetry/scripts/browser-consumer.mjs
fi

if [[ "${PROOF_STRESS:-0}" == "1" ]]; then
  unset PROOF_SECOND_ORIGIN
  if [[ ${PROOF_REPLICAS:-1} == 2 ]]; then
    # Separate process, same registration and release. The SDK gives it its own instance ID.
    PROOF_SECOND_ORIGIN="http://127.0.0.1:$(python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1])')"
    export PROOF_SECOND_ORIGIN
    PUBLIC_ORIGIN="$PROOF_SECOND_ORIGIN" node "$consumer_dir/consumer.mjs" &
    replica_pid=$!
    curl -fsS --retry 20 --retry-connrefused --retry-delay 1 "$PROOF_SECOND_ORIGIN" >/dev/null
  fi
  node packages/telemetry/scripts/sustained-consumer.mjs
fi
