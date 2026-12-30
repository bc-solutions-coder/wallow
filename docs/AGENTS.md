# Documentation changes

- Check [DocFX configuration](../docfx.json) for the Markdown source and exclusions.
  Use lowercase kebab-case for guides. Add each page to [the sidebar](toc.yml) and
  use relative Markdown links within the published site. Generated API pages have
  their own navigation. Keep agent instructions outside site content.
- Keep current procedures in their owning guide. Cite code, tests or manifests
  for current behavior. Check issue bodies, comments, tests and inbound links
  before retiring a file. Keep evidence at a pinned revision when it would
  confuse current searches. Keep paths that open issues still use.
- Commit implementation plans under `docs/plans/<YYYY-MM-DD>/<HHmm>-<name>.md`.
  Start with `**status: active**`. Mark completed or superseded plans in place.
  Record issue-specific findings in the issue.
- Run `python3 scripts/ci/docs_check.py` with PyYAML installed to compare the
  sidebar, workflow references, framework, issue forms, workspace commands and
  repository links with the current tree. After building, run
  `python3 scripts/ci/docs_check.py --site` to check local links and fragments
  on rendered guide pages. Generated API pages have separate navigation.
- From the root, restore workspace dependencies, run `dotnet restore api/Wallow.slnx`
  and `dotnet tool restore`, then `./scripts/docs-serve.sh --build-only`.
  With Playwright Chromium installed, run
  `pnpm --filter @bc-solutions-coder/testing test:docfx`. Check the
  [CI docs job](../.github/workflows/ci.yml) for the full sequence.
