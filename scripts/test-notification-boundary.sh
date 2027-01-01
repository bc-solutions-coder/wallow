#!/usr/bin/env bash
# Deploy the operator manifest unchanged. Only the fixture CA and isolated peers are added.
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
umask 077
project="wallow-gateway-$(openssl rand -hex 8)"
temp=$(mktemp -d)
compose=(docker compose --env-file /dev/null --project-name "$project" --file "$temp/docker/docker-compose.notification-gateway.yml" --file "$temp/docker/fixture.yml")

cleanup() {
  if [[ -f "$temp/docker/fixture.yml" ]]; then
    "${compose[@]}" down --volumes --timeout 5
  fi
  rm -rf "$temp"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

# Run the shipped files with the public code permissions recorded by the bundle.
# Only the external harness and disposable credentials come from this checkout.
scripts/deployment-bundle.sh "$temp/bundle.tgz"
tar -xzpf "$temp/bundle.tgz" -C "$temp"
export GATEWAY_HOST=gateway.example.test
export GATEWAY_ROUTES_FILE="$temp/routes.json" GATEWAY_KEY_FILE="$temp/gateway.key" GATEWAY_CERT_FILE="$temp/gateway.crt"
for host in gateway smtp; do
  openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj "/CN=$host.example.test" \
    -addext "subjectAltName=DNS:$host.example.test" -out "$temp/$host.crt" -keyout "$temp/$host.key" 2>/dev/null
done
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$temp/firebase.key" 2>/dev/null
python3 scripts/gateway/test_boundary.py prepare "$temp"
chmod 0444 "$temp"/*.{crt,key,json}
cat >"$temp/docker/fixture.yml" <<'YML'
services:
  notification-gateway:
    networks:
      reports:
        aliases: [gateway.example.test]
    environment:
      SSL_CERT_FILE: /run/smtp.crt
    volumes:
      - ../smtp.crt:/run/smtp.crt:ro
      - ../firebase.json:/run/firebase/FCM_KEY.json:ro
    healthcheck:
      interval: 2s
      retries: 30
  smtp:
    image: axllent/mailpit:v1.35.1@sha256:1f1a10999bb1ff72519f4d2693b1e08d878dd90f3beeb6abb5ecf1889f960721
    environment:
      MP_SMTP_BIND_ADDR: 0.0.0.0:465
      MP_SMTP_TLS_CERT: /run/smtp.crt
      MP_SMTP_TLS_KEY: /run/smtp.key
      MP_SMTP_REQUIRE_TLS: "true"
      MP_SMTP_AUTH_ACCEPT_ANY: "true"
      MP_SMTP_MAX_RECIPIENTS: "1"
      MP_SMTP_ALLOWED_RECIPIENTS: ".*@example[.]org"
    volumes:
      - ../smtp.crt:/run/smtp.crt:ro
      - ../smtp.key:/run/smtp.key:ro
    networks:
      delivery:
        aliases: [smtp.example.test]
    healthcheck:
      test: ["CMD", "/mailpit", "readyz"]
      interval: 2s
      timeout: 5s
      retries: 30
  caller:
    image: caronc/apprise:2.5.0@sha256:de8e106786d77012dd8369b4647a4863ce6a0c28ebba2d8663425f7004898e33
    command: ["sleep", "600"]
    volumes:
      - ../gateway.crt:/run/gateway.crt:ro
      - ../callers.json:/run/callers.json:ro
    networks: [sender]
  reports:
    image: python:3.11-alpine
    command: ["sleep", "600"]
    volumes:
      - ../gateway.crt:/run/gateway.crt:ro
      - ../reports.json:/run/callers.json:ro
    networks: [reports]
networks:
  reports:
    internal: true
YML
sed -i "s/FCM_KEY/$(cat "$temp/fcm-id")/" "$temp/docker/fixture.yml"
"${compose[@]}" up --wait --wait-timeout 120
runtime=(python3 "$temp/scripts/gateway/check_runtime.py"
  --gateway "$("${compose[@]}" ps -q notification-gateway)"
  --host gateway.example.test --sender "${project}_sender" --delivery "${project}_delivery"
  --relay "$("${compose[@]}" ps -q smtp)" --ca-file /run/smtp.crt
  --additional-sender "${project}_reports" "$("${compose[@]}" ps -q reports)")
caller=$("${compose[@]}" ps -q caller)
if "${runtime[@]}" --caller "$caller" 2>/dev/null; then
  echo 'Undeclared Firebase mount accepted' >&2
  exit 1
fi
runtime+=(--firebase-key "$(cat "$temp/fcm-id")")
"${runtime[@]}" --caller "$caller"
if "${runtime[@]}" --caller "$caller" --host wrong.example.test 2>/dev/null; then
  echo 'Unapproved gateway hostname accepted' >&2
  exit 1
fi
if "${runtime[@]}" --before-api 2>/dev/null; then
  echo 'Undeclared sender accepted' >&2
  exit 1
fi
"${compose[@]}" exec -T notification-gateway python3 - settings < scripts/gateway/test_boundary.py
for phase in reject accept; do
  for app in caller reports; do
    "${compose[@]}" exec -T "$app" python3 - "$phase" "$app" < scripts/gateway/test_boundary.py
  done
  "${compose[@]}" logs --no-color --no-log-prefix notification-gateway > "$temp/log"
  expected=0
  if [[ $phase == accept ]]; then expected=4; fi
  python3 scripts/gateway/test_boundary.py logs "$temp" "$expected"
done
"${compose[@]}" exec -T notification-gateway python3 - receipts < scripts/gateway/test_boundary.py
