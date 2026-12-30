---
name: docs-review
description: Review documentation affected by an implementation, correct stale claims and record the result before a Git push in Wallow.
---

1. Inspect the requested changes and the actual outgoing range. Start with
   `git diff --stat <base> <tip>`. Check changed paths, deleted symbols and old names.
   Read the relevant diff and scope guides. Include every area touched.
2. Follow the nearest README, current public guide, examples and agent instructions
   that explain that behavior. Search for the affected command, option, endpoint or
   default. Check both new and old names. Use the implementation, manifests and
   passing tests as evidence. Historical plans and release notes are context.
3. Update incorrect guidance and affected links in the same branch. Run the relevant
   example or test when feasible. Verify the DocFX navigation for moved pages.
   Leave accurate documentation alone. State why it still applies.
4. For an authorized push, run `git push --dry-run` with the intended remote and
   refspec. Follow the [review procedure](../../../CONTRIBUTING.md#documentation-review-before-pushing)
   for each range the hook prints. Use `updated` only for a committed correction.
   List the actual guides checked and give a specific explanation. Never approve a
   review you did not perform or bypass the hook. Recheck after changes to the tip.
5. Include the guides and verification limits in the handoff. If hooks are unavailable
   in this client, still perform and report the review. This skill grants no permission
   to commit, push, or change repository settings.
