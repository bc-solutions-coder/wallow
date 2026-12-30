---
name: implement
description: "Implement a piece of work based on a spec or set of tickets."
disable-model-invocation: true
---

Implement the work described by the user in the spec or tickets.

Use /tdd where possible, at pre-agreed seams.

Run typechecking regularly, single test files regularly, and the full test suite once at the end.

Before committing, use the `code-review` skill in pending-work mode with the
original request and any intended new files. If part of the change is already
committed, include the branch base and use mixed mode. Address verified findings
and rerun affected checks. Commit only within the requested scope.
