---
name: code-review
description: Review pending edits, a branch, a PR or both against repository standards and the requested behavior.
---

Review the same changes twice. Check repository standards independently of whether
the implementation satisfies the request. Leave the worktree and tracker unchanged.

## Process

### 1. Establish the scope

Use the scope supplied by the requester or calling workflow. Ask only when it is
unclear which changes belong to the review. Record the commands and paths used.

- **Pending work**, including pre-commit review from `implement`. Inspect
  `git status --short`, `git diff --cached` and `git diff`. Compare the combined
  result with `git diff HEAD`. List new files with `git ls-files --others --exclude-standard`
  and read intended additions separately. Preserve unrelated work and skip secrets.
- **Committed changes**. Verify the requested base with `git rev-parse --verify <base>^{commit}`.
  Use `git diff <base>...HEAD` and `git log <base>..HEAD --oneline` when HEAD is the
  requested branch. Substitute the actual head revision when reviewing another branch.
- **Mixed work**. Inspect both sets above and reconcile overlapping edits against the
  merge base. Use `git diff "$(git merge-base <base> HEAD)"` for the combined tracked
  result, then include intended new files.

A missing base is an error. When every requested set is empty, report the scope
and stop. A clean committed diff alone says nothing about pending edits.

### 2. Identify the spec source

Use the supplied task, issue, spec or PR. For linked issues follow
`docs/agents/issue-tracker.md`. If requirements are unavailable, report that
limitation and perform the standards review. Avoid inferring requirements from
unrelated plans or archived work.

### 3. Identify the standards sources

Read the root and applicable scoped `AGENTS.md` guides, `CONTRIBUTING.md`, and the tests
or configuration that enforce a rule. Distinguish enforced requirements, preferences
and documented exceptions. Check claims about the current stack against manifests.

On top of whatever the repo documents, the Standards axis always carries the **smell baseline** below: a fixed set of Fowler code smells (_Refactoring_, ch.3) that applies even when a repo documents nothing. Two rules bind it:

- **The repo overrides.** A documented repo standard always wins; where it endorses something the baseline would flag, suppress the smell.
- **Always a judgement call.** Each smell is a labelled heuristic ("possible Feature Envy"), never a hard violation. Like any standard here, skip anything tooling already enforces.

Each smell reads *what it is* → *how to fix*; match it against the diff:

- **Mysterious Name**: a function, variable, or type whose name doesn't reveal what it does or holds. → rename it; if no honest name comes, the design's murky.
- **Duplicated Code**: the same logic shape appears in more than one hunk or file in the change. → extract the shared shape, call it from both.
- **Feature Envy**: a method that reaches into another object's data more than its own. → move the method onto the data it envies.
- **Data Clumps**: the same few fields or params keep travelling together (a type wanting to be born). → bundle them into one type, pass that.
- **Primitive Obsession**: a primitive or string standing in for a domain concept that deserves its own type. → give the concept its own small type.
- **Repeated Switches**: the same `switch`/`if`-cascade on the same type recurs across the change. → replace with polymorphism, or one map both sites share.
- **Shotgun Surgery**: one logical change forces scattered edits across many files in the diff. → gather what changes together into one module.
- **Divergent Change**: one file or module is edited for several unrelated reasons. → split so each module changes for one reason.
- **Speculative Generality**: abstraction, parameters, or hooks added for needs the spec doesn't have. → delete it; inline back until a real need shows.
- **Message Chains**: long `a.b().c().d()` navigation the caller shouldn't depend on. → hide the walk behind one method on the first object.
- **Middle Man**: a class or function that mostly just delegates onward. → cut it, call the real target direct.
- **Refused Bequest**: a subclass or implementer that ignores or overrides most of what it inherits. → drop the inheritance, use composition.

### 4. Conduct both reviews

Use separate reviewers when available and authorized. Otherwise run two passes
yourself. Give each reviewer the same scope from step 1, including any new files.
For backend reviews the Codex `code-reviewer` role can check the C# changes.

- **Standards.** Supply the sources from step 3. For each violation cite the rule,
  location and actual consequence. Separate design concerns from enforced failures.
- **Spec.** Supply the request and acceptance criteria. Identify unmet requirements,
  unrequested behavior and missing verification. Skip this pass if no spec exists.

### 5. Aggregate

Use separate **Standards** and **Spec** sections. Within each, lead with the highest
impact findings. Give evidence, the triggering case and a suggested check. Report
unverified items, including tests that did not run, and state when no findings remain.

## Why two axes

A change can pass one axis and fail the other:

- Code that follows every standard but implements the wrong thing → **Standards pass, Spec fail.**
- Code that does exactly what the issue asked but breaks the project's conventions → **Spec pass, Standards fail.**

Reporting them separately stops one axis from masking the other.
