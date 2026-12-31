<div align="center">

<img src="assets/piggy-icon.svg" alt="Wallow" width="120" />

# Wallow

**A fork-first starter for multi-tenant SaaS with a .NET 11 modular monolith,
React apps and a TypeScript SDK.**

*Pre-release: Wallow has not been deployed outside local development yet, and breaking changes
to `main` are expected.*

[![CI](https://github.com/bc-solutions-coder/wallow/actions/workflows/ci.yml/badge.svg)](https://github.com/bc-solutions-coder/wallow/actions/workflows/ci.yml)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-18-4169E1?logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

</div>

---

## What is Wallow?

Wallow provides identity and role-based access, tenant isolation, notifications, file
storage, API keys and per-client branding. Fork the repo to add your product's features.

- **`api/`** is a .NET 11 modular monolith. Each of the [registered modules](api/src/Wallow.Modules.Registry/WallowModuleRegistry.cs)
  owns its PostgreSQL schema. Modules use public contracts for events and service calls.
  See [the backend guide](api/README.md).
- **`apps/` + `packages/`** are a pnpm workspace: a TypeScript SDK for same-origin OIDC (the
  BFF pattern), a shared component catalog, and three TanStack Start frontends.

Customize the [branding settings](packages/styles/branding.json) for your fork.
Review [merge driver behavior](docs/getting-started/fork-guide.md#merge-driver-setup)
when syncing configuration with upstream.

## Architecture

Like [FullStackHero](https://github.com/fullstackhero/dotnet-starter-kit), Wallow
uses **Vertical Slice Architecture** within a modular monolith. Start with the
operation you want to change. For example, the
[UpdateInquiryStatus slice](api/src/Modules/Inquiries/Wallow.Inquiries/Features/UpdateInquiryStatus/)
groups the HTTP action, command, validator, handler and event mapper together.

The write follows **A-Frame Architecture**. The handler loads the inquiry and saves
the result. The inquiry itself decides which status changes are valid, so you can
[test that rule](api/tests/Modules/Inquiries/Wallow.Inquiries.Tests/Domain/Entities/InquiryStatusTransitionTests.cs)
without starting the API or PostgreSQL.

[Trace the operation](docs/architecture/overview.md) ·
[Add a feature](docs/architecture/module-creation.md#add-a-feature)

## Repository layout

| Path | What it is |
|------|------------|
| `api/` | .NET 11 solution: the API, Aspire host, migrations, seeder, and the module registry |
| `apps/` | TanStack Start frontends: `wallow-web` (dashboard), `wallow-auth` (login/MFA), `minimal-app` (external relying-party example) |
| `packages/` | Shared TypeScript packages: SDK, UI catalog, forms, auth, styles, and friends |
| `docker/` | Compose files for infra, production, and the E2E test stack |
| `docs/` | The DocFX documentation site |
| `scripts/` | Test runners (`run-tests.sh`, `e2e.sh`) and docs helpers |

## Quick start

Follow the [developer guide](docs/getting-started/developer-guide.md#getting-started)
to install dependencies and start Wallow with Aspire. It launches the API and both
React apps in one command. If you want to run processes individually, choose
[manual Compose](docs/getting-started/developer-guide.md#manual-compose) instead.

See [local services](docs/getting-started/developer-guide.md#local-services) for ports,
the development account and how to check your first sign-in.

[Trace your first inquiry](docs/getting-started/observability.md) to see the API, Web
and Auth together in Grafana or connect an existing collector. For a packaged deployment,
choose [disabled, bundled or centralized telemetry](docs/operations/deployment.md#choose-an-observability-mode).

## Testing and quality gates

```bash
./scripts/run-tests.sh                    # backend fast suites (integration excluded)
./scripts/run-tests.sh all                # the same plus the integration suites (needs Docker)
pnpm check                                # frontend gate: format, lint, build, typecheck, test
./scripts/e2e.sh                          # containerised backend + all three Playwright suites
```

Backend detail (tiers, coverage, the integration category) is in
[`api/README.md`](api/README.md); the full picture is in the
[testing guide](docs/development/testing.md).

## Documentation

| Guide | Description |
|-------|-------------|
| [Developer guide](docs/getting-started/developer-guide.md) | Day-to-day development workflow |
| [Fork guide](docs/getting-started/fork-guide.md) | Creating a new product from Wallow |
| [Configuration](docs/getting-started/configuration.md) | Environment variables, branding, settings |
| [Identity architecture](docs/adr/0001-identity-behind-the-oidc-seam.md) | Why Identity stays in process |
| [Module creation](docs/architecture/module-creation.md) | Adding new modules |
| [Deployment](docs/operations/deployment.md) | CI/CD, Docker, and production setup |
| [Versioning](docs/operations/versioning.md) | Conventional Commits and release-please |
| [Signal catalog](docs/development/telemetry-contract.md#signal-catalog-v1) | Extend a module with logs, metrics and spans |
| [Observability](docs/operations/observability.md) | Logging, tracing, and dashboards |
| [Frontend setup](docs/development/frontend-setup.md) | The pnpm workspace, Vite, and TanStack Start |
| [Component library](docs/development/component-library.md) | The shared `@bc-solutions-coder/ui` catalog |
| [Forms](docs/development/forms.md) | The `@bc-solutions-coder/forms` authoring layer |
| [Frontend state](docs/development/frontend-state.md) | TanStack Query, auth, and the nav store |
| [Logging](docs/development/logging.md) | Structured logging across the browser and the app server |
| [Connect an external app](docs/integrations/external-app.md) | Set up an app in another repository |
| [BFF pattern](docs/integrations/bff-pattern.md) | Same-origin OIDC through the app server |
| [TypeScript SDK](docs/integrations/typescript-sdk.md) | `@bc-solutions-coder/sdk` reference |

## License

[MIT License](LICENSE)
