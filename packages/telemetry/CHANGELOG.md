# Changelog

## [1.0.0](https://github.com/bc-solutions-coder/wallow/compare/telemetry-v0.2.0...telemetry-v1.0.0) (2026-12-31)


### ⚠ BREAKING CHANGES

* **observability:** Replace WALLOW_OBSERVABILITY and its profile with OBSERVABILITY_MODE and the Compose file selectors. Set OTEL_SERVICE_NAME per process and use the telemetry package for Node export. See docs/operations/deployment.md for migration and rollback.

### Features

* **observability:** standardize OpenTelemetry and add Grafana deployment modes ([#439](https://github.com/bc-solutions-coder/wallow/issues/439)) ([7fb4410](https://github.com/bc-solutions-coder/wallow/commit/7fb4410d5188053aeb974cb63cae550de8616d28))

## [0.2.0](https://github.com/bc-solutions-coder/wallow/compare/telemetry-v0.1.0...telemetry-v0.2.0) (2026-09-08)


### Features

* **telemetry:** capture browser signals through a session relay ([e8739be](https://github.com/bc-solutions-coder/wallow/commit/e8739be89794dd73de9d467c241f6ada180cf00a))
* **telemetry:** correlate API failures and Grafana investigations ([d2389fd](https://github.com/bc-solutions-coder/wallow/commit/d2389fd315e5f88884b15901911f69dd612bee7f))
* **telemetry:** prepare independent package releases ([8b1a46c](https://github.com/bc-solutions-coder/wallow/commit/8b1a46c422dc29085dacd81811510e8ce7ed8baa))
* **telemetry:** ship installable node logs and request tracing ([4b5bbbe](https://github.com/bc-solutions-coder/wallow/commit/4b5bbbe655c6f4de1519c6ada265a1a6a6e302fb))

## Changelog

Release-please maintains this package independently under `telemetry-v*` tags.
