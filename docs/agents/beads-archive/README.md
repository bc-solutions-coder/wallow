# Look up a retired Wallow ticket

Use [GitHub Issues](https://github.com/bc-solutions-coder/wallow/issues) for current work. The
[local excerpt](issues.json) preserves the two records cited by
[#97](https://github.com/bc-solutions-coder/wallow/issues/97), `Wallow-nnk2` and `Wallow-whsz`.
Their text and status describe the retired tracker.

For any other ID, use the [frozen export](https://github.com/bc-solutions-coder/wallow/tree/9d6e807f9f221606faf66ca434a0963cfafa5c36/docs/agents/beads-archive).
From a clone that contains that revision, select just the record you need with Git and jq.

```bash
git show 9d6e807f9f221606faf66ca434a0963cfafa5c36:docs/agents/beads-archive/issues.json |
  jq --arg id 'Wallow-nnk2' '.[] | select(.id == $id)'
```

For a shallow clone, download `issues.json` from the frozen export. The old agent memories
are available there for historical research only. Use the repository's current instructions
for development.
