---
name: wallow-navigate
description: Find related files and trace Wallow features across TypeScript apps, generated SDK operations, ASP.NET actions, injected services and Wolverine messages. Use for navigation, impact analysis and finding the tests for a behavior.
---

# Navigate Wallow

Run commands from the repository root. Follow the [area guides](../../../AGENTS.md#choose-the-relevant-instructions)
and check the [glossary](../../../CONTEXT.md) for unfamiliar product terms.
Start with an SDK helper, route, message type or app file. If needed, use `rg -l`
to find a UI label, test ID or error code.

## TypeScript to C#

```sh
scripts/wallow-navigate.py http apps/wallow-auth/src/features/login/components/MagicLinkLoginForm.tsx
scripts/wallow-navigate.py http inquiriesSubmitMutation
scripts/wallow-navigate.py http ScopesList
scripts/wallow-navigate.py http ApiKeysCreateApiKey
scripts/wallow-navigate.py http 'POST /v1/storage/upload'
scripts/wallow-navigate.py http OrganizationClientsController.EnableObservability
```

Use a repository-relative app/package file, generated function or helper, operation ID,
controller action, or route template. Include the verb when multiple actions share a path.
Open the returned call sites and check imports through the feature's `api.ts`. The lookup
joins SDK exports to the committed OpenAPI snapshot and uses Wallow's
`TransformOperationId` convention to locate actions across partial controllers.
Follow the action's injected service or pass its command/query to the message lookup.

For Identity, open the partial action in `Wallow.Identity/Features/{Resource}/{Operation}/`
and the controller root in `Wallow.Identity/`. `ScopesList` maps to `Scopes/GetApiScopes`
and reads through `IApiScopeRepository`. `ApiKeysCreateApiKey` maps to `ApiKeys/CreateApiKey`
and calls `IApiKeyService`. Follow the C# test paths in the lookup. Tests either mirror
the feature path or use a shared scenario recorded in
`api/tests/Wallow.Architecture.Tests/Modules/SharedFeatureTests.json`.

For hidden Identity routes, check `Wallow.Identity/OpenIddict/`, `TestSupportController.cs`
and `api/tests/Wallow.Architecture.Tests/Modules/IdentityAdapterTests.cs`.

If a mismatch is reported, inspect the action and generator inputs. Run
`scripts/wallow-navigate.py check` to check all snapshot operations. Hidden endpoints,
aliases and dynamic requests may need a manual route search. Never hand-edit generated files.

## Wolverine

```sh
scripts/wallow-navigate.py message SubmitInquiryCommand
scripts/wallow-navigate.py message MagicLinkRequestedEvent
scripts/wallow-navigate.py message OrganizationDeletedEvent
```

Use the simple C# type name. Check the contract, publish or invoke sites, validators,
and each static or instance handler's **first parameter**. A handler can publish a
different message. Follow that message separately. A reference alone cannot establish
dispatch. Check `WallowModuleRegistry`, each module's `HandlerAssemblies` and the enabled
configuration in the API host before claiming a consumer runs.

## Codebase Memory

Use the graph for ordinary callers, callees and interface implementations. With native
MCP, select the `list_projects` entry whose root matches this checkout. Check `index_status`
and wait for an in-progress index. If missing or stale, call `index_repository` with the
absolute repository path. Use `search_graph` for qualified names. Use outbound
`trace_path` with `include_overrides=true` for DI and verify the actual registration and
configuration in source. Confirm overloads at their declarations.

If the client lacks native tools, use the same engine through the shell. The launcher
installs it automatically. Use the returned project name in place of PROJECT.

```sh
scripts/codebase-memory.sh cli list_projects --format json
scripts/codebase-memory.sh index
scripts/codebase-memory.sh cli trace_path --project PROJECT --function-name SendMagicLink --direction outbound --include-overrides --depth 1
```

CLI queries do not keep a watcher alive. Refresh with `index` after changes or when
the project is missing. If the graph is unavailable, the two source lookups above
work offline with Git and Python 3.10+. See [Cloud setup](../../../docs/agents/codebase-memory.md).

Return a short path from entry point to owner and downstream effects. Cite files and
symbols, distinguish observed references from inferred behavior and identify relevant
tests. Search tests by expected behavior as well as by symbol.
