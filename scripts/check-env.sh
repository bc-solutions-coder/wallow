#!/usr/bin/env bash
# Check documentation coverage for the Compose/example pairs below.
#
# Each interpolated variable name needs a matching NAME= or commented
# # NAME= line in the paired example. This covers optional settings as well
# as required ones. For example, production Compose supplies the one seeded
# client's ClientSecrets__wallow-web-client from required OIDC_CLIENT_SECRET.
# The Web service references the same variable. WALLOW_TRUSTED_PROXIES is
# optional and its commented assignment still documents the default.
#
# This static check considers names only. It skips full-line comments and
# allows additional example entries for the installer and other consumers.
# It cannot verify values, requiredness, credential validity or service
# behavior. Use disposable inputs for Compose validation and ./wallow check
# with an exact version for production preflight.
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root/docker"

# compose file : the .env.example a reader of that file would consult.
pairs=(
  "docker-compose.yml:.env.example"
  "docker-compose.production.yml:.env.production.example"
  "compose.notifications.yml:.env.production.example"
  "docker-compose.notification-gateway.yml:.env.notification-gateway.example"
  "compose.disabled.yml:.env.production.example"
  "compose.bundled.yml:.env.production.example"
  "compose.centralized.yml:.env.production.example"
  "docker-compose.pangolin.yml:.env.pangolin.example"
  "docker-compose.test.yml:.env.example"
  "docker-compose.apprise.yml:.env.example"
  "docker-compose.apprise-sms.yml:.env.example"
  "docker-compose.apprise-push.yml:.env.example"
  "docker-compose.shared-email.yml:.env.example"
  "docker-compose.notification-journey.yml:.env.example"
  "docker-compose.zeptomail.yml:.env.example"
  "compose.zeptomail-online.yml:.env.example"
  "turbo-cache/docker-compose.yml:turbo-cache/.env.example"
  "observability/compose.yml:observability/.env.example"
  "observability/compose.operator.yml:observability/.env.operator.example"
)

failed=0

for pair in "${pairs[@]}"; do
  compose="${pair%%:*}"
  example="${pair##*:}"

  if [ ! -f "$compose" ] || [ ! -f "$example" ]; then
    echo "==> $compose -> $example: FAIL (missing file; update the pairs list in ${BASH_SOURCE[0]##*/})"
    failed=1
    continue
  fi

  # Newline-joined rather than an array: an empty bash array expanded under
  # `set -u` is not portable back to bash 3.2, which is what macOS ships.
  missing=""
  while IFS= read -r name; do
    # The trailing `=` is load-bearing — without it a GARAGE_S3_PORT_ALT entry
    # would satisfy GARAGE_S3_PORT. The optional `#` accepts a commented line.
    grep -qE "^#? *${name}=" "$example" || missing+="    ${name}"$'\n'
    # Full-line comments are dropped first: a comment explaining the interpolation
    # grammar, or showing a ${VAR} form an operator might use, documents something
    # rather than referencing it, and demanding an .env.example entry for the word
    # in the prose is a false alarm. Only whole-line comments go — clipping from
    # the first `#` on a value line could drop a real reference out of a quoted
    # value that happens to contain one.
  done < <(grep -vE '^[[:space:]]*#' "$compose" |
    grep -ohE '\$\{[A-Za-z_][A-Za-z_0-9]*' | cut -c3- | sort -u)

  if [ -z "$missing" ]; then
    echo "==> $compose -> $example: ok"
  else
    echo "==> $compose -> $example: FAIL — referenced but not documented in $example"
    printf '%s' "$missing"
    failed=1
  fi
done

if [ "$failed" -ne 0 ]; then
  echo
  echo "Add each variable to its .env.example with the default the compose file uses."
  echo "Commenting the line out is fine when the value is optional or must stay unset."
fi

exit "$failed"
