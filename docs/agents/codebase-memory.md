# Optional local Codebase Memory

[Wallow navigation](../../.agents/skills/wallow-navigate/SKILL.md) works offline
with Git and Python 3.10+. A fresh checkout leaves Codebase Memory off. Codex
Cloud needs no install step for navigation.

## Enable MCP in one local checkout

From the root of a trusted checkout, copy the [example](../../.codex/config.toml.example)
to the Git-ignored project configuration.

```sh
cp -n .codex/config.toml.example .codex/config.toml
codex mcp get codebase-memory-mcp
```

The copy skips an existing file. If you already have local settings, merge just
the `[mcp_servers.codebase-memory-mcp]` section into that file. Restart Codex in
the checkout to start the server and index the project. To turn it off, remove
that section and restart Codex. Leave other settings intact.

## Run a one-off query without MCP

Run the [launcher](../../scripts/codebase-memory.sh) directly. Refresh the index
after edits because CLI queries do not keep a watcher running. Replace `PROJECT`
with the name listed for this checkout.

```sh
scripts/codebase-memory.sh index
scripts/codebase-memory.sh cli list_projects --format json
scripts/codebase-memory.sh cli trace_path --project PROJECT --function-name SendMagicLink --direction outbound --include-overrides --depth 1
```

With native MCP, use `list_projects` and `index_status` to confirm the checkout
and wait for indexing. Use `index_repository` with the absolute checkout path
if needed. Find qualified names with `search_graph` and follow outbound calls
with `trace_path` and `include_overrides=true`. Verify registrations in source.

## First launch

Both options use Bash on Linux or macOS. The launcher downloads a
[pinned release](https://github.com/DeusData/codebase-memory-mcp/releases/tag/v0.13.0)
with curl, verifies the archive with `sha256sum` or `shasum` and extracts it
with tar. It disables the web UI and stores the binary and local graph under
`${XDG_CACHE_HOME:-$HOME/.cache}/wallow/codebase-memory`. Disabling MCP leaves
the cache in place.

To preinstall the binary and check its version, run `scripts/codebase-memory.sh setup`.
When upgrading the launcher, update the version and platform digests together.
