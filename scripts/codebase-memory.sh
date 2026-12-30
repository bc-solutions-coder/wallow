#!/usr/bin/env bash
# No arguments starts MCP over stdio. Keep the protocol's stdout clean.
set -euo pipefail
umask 077
cd "$(dirname "$0")/.."
export CBM_ALLOWED_ROOT="$PWD"

# Use a Wallow-specific cache so auto-indexing never changes the user's global MCP settings.
base="${XDG_CACHE_HOME:-$HOME/.cache}/wallow/codebase-memory"
export CBM_CACHE_DIR="$base/graph"
version=0.13.0
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) platform=linux-amd64-portable; sha=1d5faa15a19db9237fc5ccba5820f9c8c097b9e5001e28e99df7af98614c7681 ;;
    Linux-aarch64|Linux-arm64) platform=linux-arm64-portable; sha=499af48ba7988bb32c5a416bb7eadf1d199224fa9f0f05133d83bb6da300e558 ;;
    Darwin-x86_64) platform=darwin-amd64; sha=b09ecd25a5c48c2488372cb499ede085375eb3fd5832b6eb4560051234eab2ca ;;
    Darwin-arm64) platform=darwin-arm64; sha=c4ec889c02b6d002173090ac12edd4e4070186b09375650bdf42336be63093ba ;;
    *) echo "Unsupported platform. Use scripts/wallow-navigate.py for offline lookups." >&2; exit 1 ;;
esac

bin="$base/$version/$platform/codebase-memory-mcp"
install_release() (
    mkdir -p "$(dirname "$bin")"
    temp=$(mktemp -d "$bin.XXXXXXXX")
    trap 'rm -rf -- "$temp"' EXIT
    cd "$temp"
    url="https://github.com/DeusData/codebase-memory-mcp/releases/download/v$version"
    curl --proto '=https' --proto-redir '=https' --fail --silent --show-error --location \
        --retry 2 --max-time 90 "$url/codebase-memory-mcp-$platform.tar.gz" -o release.tar.gz
    if command -v sha256sum >/dev/null; then
        echo "$sha  release.tar.gz" | sha256sum -c -
    else
        echo "$sha  release.tar.gz" | shasum -a 256 -c -
    fi
    tar -xOzf release.tar.gz codebase-memory-mcp > server
    chmod 700 server
    mv -f server "$bin"
)

if [[ ! -x "$bin" ]]; then
    install_release >&2
fi
if [[ ! -f "$base/configured" ]]; then
    "$bin" config set ui_enabled false >&2
    "$bin" config set auto_index true >&2
    touch "$base/configured"
fi

case "${1:-}" in
    setup) exec "$bin" --version ;;
    index) exec "$bin" cli index_repository --repo-path "$PWD" ;;
    *) exec "$bin" "$@" ;;
esac
