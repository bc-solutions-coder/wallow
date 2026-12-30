# Codebase Memory for Wallow

Open the Wallow checkout in a trusted Codex client that reads project MCP settings.
[The project configuration](../../.codex/config.toml) starts the server over stdio.
The first launch downloads a pinned [Codebase Memory MCP release](https://github.com/DeusData/codebase-memory-mcp/releases/tag/v0.13.0),
verifies the archive SHA-256 and caches the executable. Linux uses the portable build.
The launcher enables automatic indexing on connection and disables the web UI in
a separate Wallow cache under `${XDG_CACHE_HOME:-$HOME/.cache}/wallow/codebase-memory`.
It leaves the user's global client configuration and other projects' settings alone.

## Codex Cloud

Use an environment with this Wallow revision checked out. To preinstall the binary
in a reusable environment, add the following to its **Install script**, adjusting the
checkout path if needed, and save the setup for future chats.

```sh
bash /workspace/wallow/scripts/codebase-memory.sh setup
```

A fresh machine needs Bash, Git, curl, tar, a SHA-256 utility and HTTPS access to
GitHub release assets during setup. The index is local to the machine and checkout.
An environment snapshot can preinstall the binary without shipping an index.
A new checkout can take a little time to index.

Clients that do not load project MCP settings can use the same binary through
`scripts/codebase-memory.sh cli`. This also installs it on first demand if setup
was skipped. A shell install alone cannot add native tools to a running chat.
If an existing Codebase Memory daemon is using a different cache, use the source
lookups until that session closes. Avoid interrupting other sessions.

## Verify a fresh session

- For a trusted local Codex CLI, run `codex mcp get codebase-memory-mcp` inside Wallow.
  For a connected client, check that the native `list_projects` tool sees this checkout.
- For the shell, run `scripts/codebase-memory.sh setup` to check the version and
  `scripts/codebase-memory.sh index` to build or refresh the index.
- Use [wallow-navigate](../../.agents/skills/wallow-navigate/SKILL.md) to follow
  `inquiriesSubmitMutation` into `SubmitInquiryCommand`. These lookups need no server.
- Run `python3 -m unittest discover -s scripts/ci -p 'test_wallow_navigate.py'`
  and `scripts/wallow-navigate.py check` to verify the lookup tools.

To update the release, change the version and platform digests together in
[the launcher](../../scripts/codebase-memory.sh). Keep downloaded binaries and graph
databases out of Git.
