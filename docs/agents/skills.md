# Wallow skills

The [shared directory](../../.agents/skills/) is the discovery path. Wallow
maintains [navigation](../../.agents/skills/wallow-navigate/SKILL.md) and
[documentation review](../../.agents/skills/docs-review/SKILL.md) here.
[The lockfile](../../skills-lock.json) records the imported bundles. Some have
local changes for the Wallow tracker and review process. Review those changes
before replacing a bundle from upstream.

Use `grill-with-docs` for a design interview, `to-spec` and `to-tickets` for
approved issue work, and `implement` and `code-review` for delivery. Check the
[tracker rules](issue-tracker.md) for Wayfinder maps. `handoff` writes a summary
outside the repository. Check drafts for sensitive data before sharing.
Use the [area guides](../../AGENTS.md) for implementation standards.

## Optional tools

Personal writing, teaching, interviews, retrospectives, merge assistance and
credential wizards belong in user scope. To recover an optional skill, inspect
its exact version in the [previous bundle inventory](https://github.com/bc-solutions-coder/wallow/tree/08e7daf0f632862108de2d19df329aa56d42af8f/.agents/skills).
Review the instructions and any scripts, then copy just that directory to your
client's user skill directory. Preserve companion files and check dependencies.
For example, from a clone containing the referenced commit:

```bash
scratch=$(mktemp -d)
git archive 08e7daf0f632862108de2d19df329aa56d42af8f .agents/skills/retro | tar -x -C "$scratch"
ls "$scratch/.agents/skills/retro"
```

Use [Wallow's hooks](../../CONTRIBUTING.md#documentation-review-before-pushing)
and [issue tracker](issue-tracker.md) directly. Generic repository installers and
course exercises are outside the shared set.
