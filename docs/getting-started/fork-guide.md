# Fork Guide

How to fork Wallow, configure modules, add new functionality, and stay in sync with upstream changes.

---

[Trace your first inquiry](observability.md) to check a renamed fork with local Grafana
or connect directly to your existing collector. See the [signal catalog](../development/telemetry-contract.md#signal-catalog-v1) before extending a module.

## Overview

Wallow is designed as a base platform that teams fork and extend. Each fork becomes an independent product while retaining the ability to pull improvements from the upstream Wallow repository.

```
wallow (upstream)          your-product (fork)
    |                            |
    |-- main <----- PR -------- feature-branches
    |                            |
    |   generic improvements     |   product-specific code
    |   flow back via PR         |   lives only in fork
    |                            |
    v2.0 ---- git merge ------> fork pulls upstream
    v2.1 ---- git merge ------> fork pulls upstream
```

---

## Prerequisites

Clone your fork and run the unmodified project using the
[developer guide](developer-guide.md#getting-started) before customizing it.
For repository validation, Turbo caching and publishing, see
[Configure CI and publication](../operations/ci-publication.md).

## Trademark and Attribution

Wallow uses the [MIT License](https://github.com/bc-solutions-coder/wallow/blob/main/LICENSE).
Include the copyright and permission notices in all copies or substantial portions
of the software. Under [NOTICE](https://github.com/bc-solutions-coder/wallow/blob/main/NOTICE),
using the Wallow name to identify a derivative product requires prior written
permission from BC Solutions Ltd.

## Approach A (Recommended): Keep Namespaces, Customize via Config

The simplest fork strategy is to **keep all `Wallow.*` namespaces unchanged** and customize the user-facing product identity through configuration only:

1. Set your product name, icon, tagline, landing page and theme in
   [branding.json](https://github.com/bc-solutions-coder/wallow/blob/main/packages/styles/branding.json).
   See [branding settings](configuration.md#branding) for the available keys.
2. Set the SMTP sender in `api/src/Wallow.Api/appsettings.json`.
   Set a distinct `OTEL_SERVICE_NAME` in each server's environment.
   Keep connection secrets in local overrides or deployment settings.
3. Customize the bootstrap organization, roles and development administrator in `api/seed.json`.
4. Decide how to handle [upstream changes to configuration](#merge-driver-setup) in each clone.

> **Production seeds differently.** `api/seed.json` is the development seed; production uses the
> committed `docker/seed.production.json`, which is **secret-less** (client secrets are injected
> as `ClientSecrets__<clientId>` environment variables) and carries **no** `admin` block — a
> production deployment bootstraps its administrator through the first-run `/setup` page instead
> of configuration. Edit that file in place for your fork's clients; see the
> [Deployment Guide](../operations/deployment.md#the-production-seed-file).

### Merge Driver Setup

[.gitattributes](https://github.com/bc-solutions-coder/wallow/blob/main/.gitattributes)
marks settings, branding, seeds and selected Docker environment paths with `merge=ours`.
If you want to keep the fork's file during a content merge, enable the driver in
each clone where you merge upstream into your fork.

```bash
git config --local merge.ours.driver true
git check-attr merge -- api/src/Wallow.Api/appsettings.Development.json packages/styles/branding.json
```

| Change since the common ancestor | Result of merging upstream into the fork |
| --- | --- |
| Only upstream edited the file | Git takes the upstream file without calling the driver. |
| Only the fork edited the file | Git keeps the fork's file. |
| Both edited the file and Git invokes the driver | The driver returns success and leaves the entire fork file in place. Even independent upstream edits can disappear silently. |

The setting is local to this clone. Hosted merges and other clones may use different
drivers. Deletions and renames can still require conflict resolution.
`docker/.env` is normally untracked. Compare it privately with the updated example.

After [syncing](#syncing-upstream-changes), review both the incoming changes and
the remaining differences. Carry over new, renamed and deleted keys while preserving
intentional customizations. For example, an obsolete module flag can fail architecture
tests even if the application still starts.

## Approach B (Advanced): Full Namespace Rename

If you need to remove all `Wallow` references from source code (e.g., for white-label distribution), follow this approach. **Be aware that namespace renaming can cause silent failures** — see the checklist below.

### 1. Fork and clone

```bash
git clone git@github.com:your-org/YourProduct.git
cd YourProduct
```

The .NET side of the repository lives entirely under `api/`: the solution is `api/Wallow.slnx`, projects are under `api/src/`, and test projects under `api/tests/`. The commands below assume you run them from the repository root.

### 2. Rename the solution file

```bash
mv api/Wallow.slnx api/YourProduct.slnx
```

### 3. Rename namespaces across the codebase

Every `Wallow.*` namespace, project name, and assembly reference must become `YourProduct.*`.

**Rename directories and project files:**

```bash
# Rename project directories (deepest first, so parents stay valid mid-loop)
find api/src api/tests -depth -type d -name 'Wallow.*' | while read dir; do
  mv "$dir" "$(echo "$dir" | sed 's/Wallow\./YourProduct./')"
done

# Rename .csproj files
find api/src api/tests -name 'Wallow.*.csproj' | while read f; do
  mv "$f" "$(echo "$f" | sed 's/Wallow\./YourProduct./')"
done
```

**Replace namespace strings in all source files:**

```bash
find api \( -name '*.slnx' -o -name '*.csproj' -o -name '*.props' -o -name '*.cs' \
       -o -name '*.json' \) \
  -not -path '*/bin/*' -not -path '*/obj/*' \
  -exec sed -i '' 's/Wallow\./YourProduct./g' {} +

# Catch standalone "Wallow" references (log messages, display names, etc.)
# Review these manually — some may be intentional:
grep -rl '"Wallow"' api --include='*.cs' --include='*.json' \
  --exclude-dir=bin --exclude-dir=obj
```

Alternatively, use your IDE's global Find and Replace. JetBrains Rider handles this well with **Edit > Find and Replace in Files**.

### 4. Update the solution file references

Open `api/YourProduct.slnx` and verify all project paths point to the renamed `.csproj` files. The `sed` pass above should handle this, but confirm with:

```bash
grep 'Wallow\.' api/YourProduct.slnx
```

Should return nothing.

### 5. Update configuration and build files

| File | What to change |
|------|---------------|
| `docker/.env` | `COMPOSE_PROJECT_NAME` |
| `docker/docker-compose.yml` | Network name, container prefixes |
| `docker/docker-compose.production.yml` | Image names (`ghcr.io/<org>/<image>`), container names |
| `api/src/Wallow.Api/appsettings.json` | `Smtp:DefaultFromName`, `Logging:NamespacePrefix` |
| `packages/styles/branding.json` | `appName`, `tagline`, `appIcon` |
| `api/Directory.Build.props`, `api/Directory.Packages.props` | Any hardcoded product name or assembly prefix |
| `.github/workflows/*.yml` | Database names, connection strings, deploy paths, image names |

The .NET SDK builds container images from the API, migration and seeder projects.
Check their `ContainerRepository` properties and the image tags in
[CI](https://github.com/bc-solutions-coder/wallow/blob/main/.github/workflows/ci.yml),
Compose and the publication catalog together. The apps, including the minimal example,
have their own Dockerfiles. Build them with the repository root as context.

### 6. Rename the frontend workspace (optional)

For a new package scope, update workspace manifests and dependency keys, imports,
registry mapping, filters in scripts and workflows, and the lockfile. Follow the
[fork publication checklist](../operations/ci-publication.md#fork-configuration)
before enabling any destination.

### 7. Handler discovery — nothing to rename

Wolverine's handler discovery has **no assembly-name prefix to update**. `Program.cs` builds its
discovery list from `enabledModules.SelectMany(module => module.HandlerAssemblies)`, and each module
declares its own assemblies with `typeof(...)` anchors inside its `IWallowModule` implementation
(for example `api/src/Modules/Inquiries/Wallow.Inquiries/InquiriesModule.cs`). Renaming
namespaces moves those anchors. Preserve persisted message names, local queue addresses
and Hangfire type names separately if upgrading an existing installation.

### 8. Build and verify

```bash
dotnet restore api/YourProduct.slnx
dotnet build api/YourProduct.slnx
./scripts/run-tests.sh api/YourProduct.slnx all
pnpm check
```

The full backend run needs Docker. Pass the renamed solution explicitly until you
have updated the script's default solution and project aliases. Check CI and DocFX
inputs for paths the compiler cannot verify.

### Silent Failure Checklist

These components reference `"Wallow"` as a string literal and will **fail silently** if you rename namespaces but miss them:

| Component | File | What breaks |
|-----------|------|-------------|
| **ModuleEnricher** | `api/src/Wallow.Api/Logging/ModuleEnricher.cs` | Log enrichment stops tagging module names |
| **OpenTelemetry service** | `OTEL_SERVICE_NAME` in each server environment | Traces/metrics report wrong service name |
| **Diagnostics ActivitySource** | `api/src/Shared/Wallow.Shared.Kernel/Diagnostics.cs` | Custom traces stop appearing (`new ActivitySource("Wallow")`) |
| **SMTP DefaultFromName** | `api/src/Wallow.Api/appsettings.json` → `Smtp:DefaultFromName` | Emails show "Wallow" as sender |
| **branding.json** | `packages/styles/branding.json` → `appName` | React app titles and auth screens show "Wallow" |
| **Email templates** | `SimpleEmailTemplateService` in the Notifications module (`api/src/Modules/Notifications/Wallow.Notifications/Services/`) | Email bodies may contain hardcoded product name |
| **Container repositories** | `<ContainerRepository>` in `Wallow.Api.csproj`, `Wallow.MigrationService.csproj`, `Wallow.SeederService.csproj` | Published images keep the upstream image names |

After renaming, search for remaining literal references:

```bash
grep -r '"Wallow"' --include='*.cs' --include='*.json' \
  --exclude-dir=bin --exclude-dir=obj --exclude-dir=node_modules .
```

---

## Frontend Authentication Policy: BFF-only

Use a confidential client and a backend for frontend (BFF) for applications that
own a user session. The server handles the code exchange and keeps bearer tokens out
of browser JavaScript. Browser requests still need CSRF protection. In this workspace,
Web owns the session. Auth serves the sign-in screens and forwards requests to the
API without maintaining a separate BFF session.

For a new client, follow [external app registration](../integrations/external-app.md)
and the [integration cookbook](../integrations/integration-cookbook.md).
See the [BFF pattern](../integrations/bff-pattern.md) for session storage, CSRF
and logout. If your fork changes this policy, document the new trust boundary and
update the login journeys that depend on it.

## Origins, Issuer, and the Ingress Contract

Rebranding a fork is configuration-only, but **re-hosting** one is not: the moment you change a
hostname, a port, or a path prefix, you are editing one member of a coupled set. The API, the auth
app, and every BFF have to agree on which origin is the OIDC issuer, and the OAuth client records
have to agree on where the browser is allowed to be sent back. Change one and leave the rest and the
deployment still builds, still boots, and still passes health checks — it just fails at login.

### Change one origin, change all of them

| If you move…              | Also update                                                                                                                                                                                                                    |
| ------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **The API's public URL**  | `API_PUBLIC_URL` (production compose feeds it to `ServiceUrls__ApiUrl`, the API base URL registered applications are shown), and `API_PATH_BASE` if the prefix changed.                                                        |
| **The auth app's origin** | `AUTH_PUBLIC_URL` (production compose feeds it to the API's `OpenIddict__Issuer` and the web app's `OIDC_ISSUER`), the API's `AuthUrl` (`appsettings*.json` — the issuer fallback when `OpenIddict:Issuer` is unset), and `AUTH_BASE_PATH` if the prefix changed. `AUTH_BASE_PATH` is a **build** argument, not runtime. |
| **A frontend's origin**   | That app's `OIDC_REDIRECT_URI` and `OIDC_POST_LOGOUT_REDIRECT_URI`, **and** the URIs registered on its OAuth client — `redirectUris` / `postLogoutRedirectUris` in `api/seed.json` for seeded clients, or the application's settings in the dashboard. |
| **The parent domain**     | `COOKIE_DOMAIN` (`Authentication__CookieDomain`). It scopes the API's identity cookies, and a leading-dot value widens them to **every** subdomain of that parent, present and future. Set it as narrowly as your topology allows. Values per topology: [Reverse Proxy → Required Configuration](../operations/reverse-proxy.md#2-required-configuration-per-service). |

Prefer deriving these from one variable over setting each by hand — that is why the production
compose reads `API_PUBLIC_URL` in two places instead of taking two independent inputs. Whether the
issuer is the API's origin or the auth app's is an environment-by-environment decision, and this
repository answers it differently in dev, E2E, and production; the table and the reasoning are in
[The Issuer and Origin Contract](../integrations/bff-pattern.md#the-issuer-and-origin-contract).

### Giving another app a path prefix

Only `wallow-auth` currently has a base-path knob (`AUTH_BASE_PATH`). If you put `wallow-web`
behind a path prefix too, the prefix has to reach that app's **branding assets**, not
just its router. It imports `appIconUrl` and `forkResolvedBranding` from
`@bc-solutions-coder/styles` directly, and the package resolves them at the **site** root: it ships
a prebuilt bundle, so its own `import.meta.env.BASE_URL` is whatever it was when the package was
built, never yours. Behind a path-based ingress the site root is a *different app*, so the icons
silently resolve into it.

Mirror `apps/wallow-auth/src/shared/lib/branding.ts`: one per-app module that hands the prefix to
the package's base-path-aware functions (`toAppIconUrl`, `resolveForkBranding`, and
`mergeClientBranding` for fetched client branding) exactly once, with every screen importing
branding from that module rather than from the package. The string arithmetic itself —
`normalizeBasePath`, `toViteBase`, `stripBasePath`, `withBasePath` — is already shared in
`@bc-solutions-coder/env/base-path`; only the binding is per-app. Note that the prefix is a **build**
argument, not a runtime one, for the reason given in `apps/wallow-auth/src/shared/lib/base-path.ts`.

### Two contracts a fork must not break silently

Both of these hold regardless of how you rebrand or re-host, and both fail in ways that do not point
back at the change that caused them.

1. **Your ingress must send `X-Forwarded-Proto: https`, and the frontends must trust it.** The
   reference stack ships a Caddy ingress
   ([Deployment → Routing Topologies](../operations/deployment.md#2-routing-topologies)), and
   replacing it is supported — but the replacement inherits this requirement. Without the header the
   API builds `http://` redirect URIs and discovery documents, `Secure` cookie logic misreads the
   connection, and server-rendered queries compute a different base URL than the browser does, so
   hydration re-fetches instead of reusing. The Node apps believe the header only from a peer inside
   `WALLOW_TRUSTED_PROXIES` (the production compose defaults it to `private`), so an ingress on an
   address outside that list re-creates the same symptoms with the header present. Details on the proxy side are in
   [Reverse Proxy → Forwarded Headers](../operations/reverse-proxy.md#4-forwarded-headers); the
   frontend consequences are in
   [What the BFF requires from your ingress](../integrations/bff-pattern.md#what-the-bff-requires-from-your-ingress).
2. **The OIDC callback must stay a top-level GET redirect.** The login-transaction cookie holding
   the PKCE verifier, `state`, and `nonce` is written `SameSite=Lax`, which survives a top-level
   navigation and nothing else. Switching to `response_mode=form_post`, or running the flow in an
   iframe, means the cookie is never sent and every callback 400s. See
   [The Callback Must Stay a Top-Level GET Redirect](../integrations/bff-pattern.md#the-callback-must-stay-a-top-level-get-redirect).

---

## Data Protection (GDPR)

If you operate a fork that processes personal data of EU residents, you are the **data controller**. Key responsibilities:

- Update the privacy policy (`/privacy` page) to reflect your organization
- Configure data retention policies appropriate for your jurisdiction
- Ensure the `NOTICE` file attribution does not imply upstream Wallow is the data processor
- Review tenant data isolation — each module uses separate PostgreSQL schemas with query filters on `TenantId`

---

## Configuring Modules

The [module registry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
lists five modules. Identity is required and owns API keys. Branding, Storage,
Notifications and Inquiries are optional.

### Enabling and disabling modules

Modules are controlled by the `FeatureManagement` section in `appsettings.json`. Each key maps to `Modules.{ModuleName}` with a boolean value:

```json
{
  "FeatureManagement": {
    "Modules.Branding": true,
    "Modules.Storage": true,
    "Modules.Notifications": true,
    "Modules.Inquiries": true
  }
}
```

Only the four optional modules have switches. Identity and its API keys are always registered.

To disable a module, set its value to `false`:

```json
{
  "FeatureManagement": {
    "Modules.Storage": false
  }
}
```

This is wired in `WallowModules.cs`: `IsModuleFlagEnabled` reads `FeatureManagement:Modules.{Name}` straight off `IConfiguration` once at startup, and filters `WallowModuleRegistry.All` down to the enabled set. Identity is always registered as a required platform dependency. When a module is disabled, its DI services, HTTP controllers, and Wolverine handlers are all excluded from the application — the endpoints return 404 and are absent from the OpenAPI document.

The value must be a **scalar boolean**. An absent key reads as disabled, but a key present as anything other than `true`/`false` — a `Microsoft.FeatureManagement` filter object with `EnabledFor` or `RequirementType`, say — makes the host **refuse to start**. A module flag is read once at startup, so there is no request in flight for a filter to evaluate against, and a module that silently disabled itself would take its endpoints with it. Gate request-scoped behaviour *inside* the module instead of switching the module off.

`IFeatureManager` itself is still registered (`services.AddFeatureManagement()`) and is still the supported extension point for **your fork's own** feature flags — inject it in your handlers and controllers as usual. It is only Wallow's module enable/disable gating that no longer goes through it.

Its **database schema is still migrated**, though: `Wallow.MigrationService` deliberately ignores feature flags and migrates every module the platform ships. A fork that disables a module can therefore re-enable it later without a manual migration step.

### Module-specific configuration

Each module reads its own configuration section from `appsettings.json`. See the [Configuration Guide](configuration.md) for the sections a fork is most likely to change (`Smtp`, `Storage`, `Logging`, etc.); `appsettings.json` itself remains the complete list.

### Environment-specific overrides

Follow the [configuration guide](configuration.md#environment-specific-configuration)
for environment overrides. For a feature flag, preserve the period inside the module
name. For example, the environment key for `FeatureManagement:Modules.Storage` is
`FeatureManagement__Modules.Storage`.

## Adding a New Module

Keep product changes in your own module where possible. If you renamed the solution,
use your fork's project names throughout the upstream examples. Choose the guide for
each step.

| Task | Guide |
| --- | --- |
| Create projects, register the module and enable its API | [Module creation](../architecture/module-creation.md) |
| Scope reads and writes to a tenant | [Authorization](../architecture/authorization.md#multi-tenancy-authorization) and [database development](../development/database-development.md) |
| Add endpoints and permission checks | [API development](../development/api-development.md) |
| Publish events or consume another module's contracts | [Messaging](../architecture/messaging.md) |
| Add and apply schema changes | [Database migrations](../development/database-migrations.md) |
| Verify boundaries and behavior | [Testing](../development/testing.md) and [the pre-PR checklist](../architecture/module-creation.md#pre-pr-checklist) |

If a change belongs outside the module registry, consider a plugin.

## Adding Plugins and Extensions

Wallow includes a plugin system for product-specific extensions that load dynamically without modifying core code. Plugins are the recommended way to add fork-specific functionality because they don't create merge conflicts when syncing upstream.

### Plugin structure

A plugin is a .NET class library that implements `IWallowPlugin` and ships with a `plugin.json` manifest:

```
plugins/
  your-plugin/
    plugin.json
    YourPlugin.dll
```

**Manifest (`plugin.json`):**

```json
{
  "id": "your-plugin",
  "name": "Your Plugin",
  "version": "1.0.0",
  "description": "Product-specific extension",
  "author": "Your Team",
  "minWallowVersion": "4.0.0",
  "entryAssembly": "YourPlugin.dll",
  "dependencies": [],
  "requiredPermissions": ["storage:read", "messaging:send"],
  "exportedServices": []
}
```

All ten keys are required — `PluginManifest` is a positional record, so a missing one fails deserialization. `minWallowVersion` is **declarative only**: nothing in the loader compares it against the backend's `<Version>` (currently `4.0.0` in `api/Directory.Build.props`). Record the version you actually built against; do not expect it to stop a mismatched plugin from loading.

**Plugin entry point:**

```csharp
public class YourPlugin : IWallowPlugin
{
    public PluginManifest Manifest => // loaded from plugin.json

    public void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        // Register your DI services
    }

    public Task InitializeAsync(PluginContext context)
    {
        // Run startup logic
        return Task.CompletedTask;
    }

    public Task ShutdownAsync()
    {
        // Cleanup
        return Task.CompletedTask;
    }
}
```

### Plugin configuration

```json
{
  "Plugins": {
    "PluginsDirectory": "plugins/",
    "AutoDiscover": true,
    "AutoEnable": false,
    "Permissions": {
      "your-plugin": ["storage:read", "messaging:send"]
    }
  }
}
```

| Setting | Default | Description |
|---------|---------|-------------|
| `PluginsDirectory` | `plugins/` | Directory to scan for plugin assemblies |
| `AutoDiscover` | `true` | Automatically discover plugins on startup |
| `AutoEnable` | `false` | Automatically load all discovered plugins |
| `Permissions` | `{}` | Per-plugin permission grants |

Plugins are loaded in an isolated `AssemblyLoadContext`, so they cannot interfere with core module assemblies.

### When to use plugins vs modules

| Use case | Approach |
|----------|----------|
| Generic capability useful across products | Module in core Wallow |
| Product-specific feature that only your fork needs | Plugin |
| Feature you want to develop in your fork and later contribute upstream | Start as a plugin, then convert to a module when contributing |

---


## Syncing Upstream Changes

### Initial setup (one-time)

In the fork clone, check `git remote -v` and add the upstream remote if missing.

```bash
git remote add upstream https://github.com/bc-solutions-coder/wallow.git
```

### Pulling updates

Start with a clean working tree on your fork's integration branch. Review incoming
configuration changes before merging. For a release, substitute its fetched tag for
`upstream/main` when setting `target`. Use the same target throughout the review.

```bash
git fetch upstream --tags
target=upstream/main
git diff "$(git merge-base HEAD "$target")" "$target" -- ':(attr:merge=ours)'
git merge "$target"
```

Once any conflicts are resolved, compare the result with upstream, including files
that merged cleanly. Check the [driver behavior](#merge-driver-setup) before
accepting or discarding differences.

```bash
git diff "$target" HEAD -- ':(attr:merge=ours)'
```

### Resolving conflicts

Conflicts typically occur in files where you renamed `Wallow` to `YourProduct`. The recommended workflow:

1. Accept the upstream version of the conflicted file
2. Re-apply the `Wallow -> YourProduct` replacement on that file
3. Review the diff to confirm the upstream logic change was preserved

For large upstream merges, consider cherry-picking specific commits:

```bash
git cherry-pick <commit-hash>
```

### Reducing merge friction

- **Avoid modifying shared projects** -- `Shared.Kernel` and `Shared.Contracts` are the highest-conflict areas. Extend them sparingly.
- **Keep product-specific logic in plugins or your own modules** -- not in core projects.
- **Merge upstream regularly** -- small, frequent merges are easier than large catch-up merges.
- **Prefer extending over modifying** -- when adding features to existing modules, add new files rather than editing existing ones where possible.
- **Track upstream-intended commits** -- prefix commits meant for contribution with `[wallow]` in the commit message for easy identification.

### Recommended sync cadence

| Stage | Cadence |
|-------|---------|
| Active upstream development | Weekly merge |
| Stable upstream, active fork development | Bi-weekly merge |
| Both stable | Monthly merge or on release tags |

---

## Contributing Changes Back Upstream

When you build something generic in your fork that would benefit the base platform, contribute it back via pull request.

### Workflow

1. **Build the feature in your fork** -- develop and validate it in your product context.
2. **Identify generic vs product-specific parts** -- separate business logic that is product-specific from infrastructure that is reusable.
3. **Re-implement generically in a clean branch off upstream/main:**

```bash
git fetch upstream
git checkout -b feat/my-feature upstream/main
# Implement the generic version
git push origin feat/my-feature
```

4. **Open a PR against the upstream repository** following Wallow's commit conventions (`feat:`, `fix:`, etc.).
5. After the PR merges, [sync the fork](#syncing-upstream-changes). Check for overlapping
   implementations before removing any fork-specific code.

### Guidelines for upstream contributions

- Remove all product-specific references, naming, and configuration.
- Add a [vertical slice](../architecture/module-creation.md#add-a-feature) to the owning module.
  Follow its conventions for strongly typed IDs and `Result<T>`. Use the
  [A-Frame write example](../architecture/overview.md#how-does-a-write-work) for business rules.
- Follow the upstream [testing guide](../development/testing.md) and add coverage for changed behavior.
- Publish integration events through [shared or module-owned contracts](../architecture/messaging.md).
  Keep domain logic and persistence inside the module.
- Update documentation in `docs/` if adding a new module or significant feature.

---

## Checklist (Approach A)

- [ ] Fork created and cloned
- [ ] `packages/styles/branding.json` customized with your product identity
- [ ] SMTP configured, distinct `OTEL_SERVICE_NAME` per server, connection secrets supplied externally
- [ ] `api/seed.json` configured with your bootstrap organization and admin
- [ ] [Merge driver behavior](#merge-driver-setup) reviewed for this clone
- [ ] `dotnet build api/Wallow.slnx` succeeds
- [ ] `./scripts/run-tests.sh all` and `pnpm check` pass
- [ ] Upstream remote added for future syncing
- [ ] Module toggles configured in `FeatureManagement` section

## Checklist (Approach B -- Full Rename)

- [ ] All `Wallow.*` references renamed to `YourProduct.*`
- [ ] `api/Wallow.slnx` renamed and project paths updated
- [ ] Docker Compose configuration updated
- [ ] CI/CD workflows updated
- [ ] `<ContainerRepository>` properties updated in the three publishable projects
- [ ] React app Dockerfiles checked (`apps/wallow-web/`, `apps/wallow-auth/`)
- [ ] `dotnet build api/YourProduct.slnx` succeeds
- [ ] `./scripts/run-tests.sh api/YourProduct.slnx all` and `pnpm check` pass
