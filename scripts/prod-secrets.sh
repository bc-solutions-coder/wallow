#!/usr/bin/env bash
#
# Generate docker/.env.production from docker/.env.production.example, replacing
# every generatable secret with a fresh random value.
#
# BOOTSTRAP ONLY — this writes a new file and REFUSES to touch an existing one.
# There is deliberately no rotate mode. Rotating a live deployment's secrets is
# not a text substitution: POSTGRES_PASSWORD has to change in the database in the
# same operation as the file, a GARAGE_ACCESS_KEY mismatch for an existing
# key name stops Garage, and BFF_COOKIE_PASSWORD has an overlap protocol
# (BFF_COOKIE_PASSWORDS, documented in the example file). A script that rewrote
# those in place would look like it had rotated them while leaving the running
# stack unable to authenticate to itself.
#
# WHAT IT DOES NOT FILL IN. Two kinds of value are left exactly as the example
# file has them, because no amount of entropy is the right answer:
#
#   - Operator-supplied credentials. Supply SMTP_PASSWORD only for direct or
#     mixed. Managed credentials live in a separate read-only file.
#   - Deployment identity. API_PUBLIC_URL, COOKIE_DOMAIN,
#     SEED_FILE_HOST_PATH and friends describe where this deployment lives.
#     They ship with wallow.dev defaults that are wrong for your fork.
#
# So the output is not deployable on its own — it is the half a machine can do,
# and the summary printed at the end is the half you still owe it.
#
# HEX, NOT BASE64, everywhere. Several of these land inside URLs that
# docker-compose.production.yml builds by interpolation — VALKEY_PASSWORD
# becomes redis://:${VALKEY_PASSWORD}@valkey:6379 — where a base64 '/' or '+'
# silently truncates the host instead of failing loudly.

set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
template="$repo_root/docker/.env.production.example"
output="${1:-$repo_root/docker/.env.production}"

if ! command -v openssl >/dev/null 2>&1; then
  echo "error: openssl not found on PATH; it is the only source of entropy here" >&2
  exit 1
fi

if [ ! -f "$template" ]; then
  echo "error: template not found: $template" >&2
  exit 1
fi

# Refusing beats overwriting. An existing .env.production is either a live
# deployment's secrets or a half-finished edit; both are worse to lose than a
# rerun is to be denied. Write elsewhere by passing a path, or move the old one.
if [ -e "$output" ]; then
  echo "error: $output already exists — refusing to overwrite it." >&2
  echo "       Move it aside first, or pass a different output path:" >&2
  echo "         ${BASH_SOURCE[0]##*/} /tmp/.env.production.new" >&2
  exit 1
fi

# The shapes below are not interchangeable, and the ones that look arbitrary are
# not: GARAGE_ACCESS_KEY must be 'GK' plus exactly 24 hex characters and
# GARAGE_SECRET_KEY exactly 64, because Garage validates both on import.
secret_for() {
  case "$1" in
    POSTGRES_PASSWORD | VALKEY_PASSWORD | GARAGE_RPC_SECRET | GARAGE_ADMIN_TOKEN | \
      GARAGE_SECRET_KEY | OIDC_CLIENT_SECRET | BFF_COOKIE_PASSWORD | \
      OPENIDDICT_SIGNING_CERT_PASSWORD | OPENIDDICT_ENCRYPTION_CERT_PASSWORD)
      openssl rand -hex 32
      ;;
    IDENTITY_SIGNING_KEY)
      openssl rand -hex 48
      ;;
    GARAGE_ACCESS_KEY)
      printf 'GK%s' "$(openssl rand -hex 12)"
      ;;
    GF_ADMIN_PASSWORD)
      openssl rand -hex 24
      ;;
    *)
      return 1
      ;;
  esac
}

# Newline-joined rather than an array: an empty bash array expanded under
# `set -u` is not portable back to bash 3.2, which is what macOS ships.
generated=""

umask 077
while IFS= read -r line || [ -n "$line" ]; do
  case "$line" in
    [A-Z]*=*)
      name="${line%%=*}"
      if value="$(secret_for "$name")"; then
        printf '%s=%s\n' "$name" "$value"
        generated+="$name"$'\n'
        continue
      fi
      ;;
  esac
  printf '%s\n' "$line"
done <"$template" >"$output"
chmod 600 "$output"

count="$(printf '%s' "$generated" | grep -c . || true)"
echo "Wrote $output ($count secrets generated, mode 600)."
echo

# Only UNCOMMENTED placeholders block a deployment. Commented ones (like the
# BFF_COOKIE_PASSWORDS rotation example) are supposed to stay placeholders
# until someone opts in.
remaining="$(grep -nE '^[A-Z][A-Z_0-9]*=.*CHANGE_ME' "$output" || true)"
if [ -n "$remaining" ]; then
  echo "STILL PLACEHOLDER — no random value is the right one for these:"
  printf '%s\n' "$remaining" | sed 's/^/  /'
  echo
fi

echo "STILL YOURS TO SET — the example file's values describe wallow.dev, not your deployment:"
echo "  API_PUBLIC_URL / AUTH_PUBLIC_URL / WEB_PUBLIC_URL / COOKIE_DOMAIN"
echo "  VERSION, SEED_FILE_HOST_PATH, NOTIFICATIONS_MODE"
echo "  direct/mixed require SMTP settings including SMTP_PASSWORD."
echo "  managed/mixed require NOTIFICATIONS_GATEWAY_ORIGIN and a private NOTIFICATIONS_CONFIG_FILE."
echo
echo "Choose WALLOW_EDGE=direct (Caddy), external (host proxy), or pangolin"
echo "(Newt tunnel, requires PANGOLIN_* and NEWT_* settings)."
echo "Select OBSERVABILITY_MODE=disabled, bundled or centralized separately."
echo "For a new installation with docker/.env.production and matching seed URLs,"
echo "run ./wallow check VERSION then ./wallow install VERSION from the deployment root."
echo "See docs/operations/deployment.md for routing, backups and upgrades."
