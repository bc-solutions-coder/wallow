# Wallow Platform

Fork Wallow to build a multi-tenant SaaS product with a .NET 11 API, React apps
and a TypeScript SDK for same-origin OIDC sign-in.

The API is a **modular monolith**. **Vertical Slice Architecture** keeps the code for
each operation together. **A-Frame Architecture** separates business decisions from
database access and messaging. [Follow an inquiry status change](architecture/overview.md)
to see how these choices fit together.

## Getting Started

- [Developer Guide](getting-started/developer-guide.md#getting-started) — start Wallow with Aspire or manual Compose
- [Technology Stack](getting-started/technology-stack.md) — tools, versions and the projects that use them
- [Onboarding](getting-started/onboarding.md) — trace a request and find your first tests
- [Fork Guide](getting-started/fork-guide.md) — customize Wallow and sync with upstream
- [Configuration](getting-started/configuration.md) — environment and runtime configuration

## Architecture

- [Architecture Overview](architecture/overview.md) — modules, vertical slices and A-Frame Architecture
- [Module Creation](architecture/module-creation.md) — adding features and modules
- [Messaging](architecture/messaging.md) — Wolverine event patterns
- [Identity architecture](adr/0001-identity-behind-the-oidc-seam.md) — why Identity stays in process

## Development

- [API Development](development/api-development.md) — controller patterns and error handling
- [Database Development](development/database-development.md) — EF Core patterns and query conventions
- [Testing](development/testing.md) — test practices and conventions
- [Frontend Setup](development/frontend-setup.md) — the TanStack Start apps and the shared packages they build on
- [Component Library](development/component-library.md) — the `@bc-solutions-coder/ui` catalog

## Integrations

- [Connect an external app](integrations/external-app.md) — registration, SDK, runtime secrets, and deployment checks
- [BFF Pattern](integrations/bff-pattern.md) — same-origin OIDC through the app server
- [TypeScript SDK](integrations/typescript-sdk.md) — `@bc-solutions-coder/sdk` auth and API client
- [Integration Cookbook](integrations/integration-cookbook.md) — wiring the SDK into an existing app

## Operations

- [Deployment](operations/deployment.md) — CI/CD and infrastructure
- [Versioning](operations/versioning.md) — semver via Conventional Commits
- [Observability](operations/observability.md) — logging, metrics, tracing
