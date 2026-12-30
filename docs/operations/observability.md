# Observability

## Choose the destination

| Need | Stack | How it is enabled |
| --- | --- | --- |
| Local resources, console output and .NET traces | Aspire dashboard | Start AppHost and follow the dashboard link it prints. |
| Local Grafana and bundled dashboards | Alloy and Grafana LGTM in development Compose | Start the two optional telemetry services described below. |
| Diagnostics beside one production installation | Production Compose `observability` profile | Set `WALLOW_OBSERVABILITY=true` with a private `GF_ADMIN_PASSWORD` in the installer environment. |
| Independent storage, authenticated ingestion and restricted operator access | [Separate observability project](https://github.com/bc-solutions-coder/wallow/blob/main/docker/observability/README.md) | Provision its own data directory, credentials and network. Select the query, ingestion and operator components explicitly. |

The production profile and independent project have different collectors,
credentials and storage. Starting one does not configure applications to
send to the other. Confirm the destination for each signal before diagnosing
missing data.

## Local Development

Follow [optional telemetry](../getting-started/developer-guide.md#optional-telemetry)
to start only `alloy` and `grafana-lgtm` alongside Aspire or manual Compose.
[Development Compose](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.yml)
binds Alloy gRPC to `127.0.0.1:4317`, HTTP to `127.0.0.1:4318` and Grafana
to <http://localhost:3001>. Sign in as `admin` with the `GF_ADMIN_PASSWORD`
from `docker/.env`.

- **Aspire.** AppHost points Node logging at the local HTTP receiver.
  It does not start Alloy. Check the actual API exporter endpoint in Aspire
  before looking for those traces in Tempo.
- **Standalone API.** To export standard OTLP traces and metrics to local
  Alloy, start the API with `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317`
  and gRPC. For browser log batches, configure the Node servers with
  `OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4318` over HTTP.
- **Dashboards.** Local Compose mounts
  [four dashboards](https://github.com/bc-solutions-coder/wallow/tree/main/docker/grafana/dashboards)
  covering ASP.NET Core, .NET runtime, module overview and SLO monitoring.
  The module panels derive labels from route patterns. Check the recorded
  `http_route` before assuming a missing module has no traffic.

Generate a known, non-sensitive request and check the matching UTC time
range in Grafana Explore. Choose Tempo for traces, Loki for logs and
Prometheus for metrics. Inspect actual service names and available fields.
For example, try `{ status = error }` in Tempo or search Prometheus for
`http_server_request_duration_seconds_count` if the exporter emits that
histogram. For a problem response, [extract the trace ID](request-correlation.md)
before searching Tempo. Opaque request references require a log search.

## Production configuration

### Bundled Alloy and LGTM

[Production Compose](https://github.com/bc-solutions-coder/wallow/blob/main/docker/docker-compose.production.yml)
sets the API's `OTEL_EXPORTER_OTLP_ENDPOINT` to `http://alloy:4317` and
`OTEL_SERVICE_NAME` to `wallow-api`. The Node apps receive `http://alloy:4318`.
These settings remain present with the profile off. Only the enabled profile
starts Alloy and LGTM. [Alloy](https://github.com/bc-solutions-coder/wallow/blob/main/docker/alloy/config.alloy)
forwards received signals to `grafana-lgtm:4317` on the bridge.

Grafana binds to `127.0.0.1:3001` on the deployment host. Use an authorized
private tunnel for remote access. The production service has no persistent
LGTM data mount or development dashboard mounts. Plan for data loss on
recreation. If you need independent storage, see the next section.

### Independent project

Use the [operator runbook](https://github.com/bc-solutions-coder/wallow/blob/main/docker/observability/README.md)
for setup, backup boundaries, provisioning and verification. `setup.py`
initializes Garage and starts the `query` profile with Loki, Tempo, Prometheus
and Grafana. Add `ingestion` to run the authenticated gateway and Alloy.
The operator overlay adds a separate Newt tunnel and identity boundary.
Keep the control listener, storage services and metrics listeners private.

Separation matters in application configuration.

- **Registration.** The Identity provisioner uses `Telemetry:ControlEndpoint`,
  `Telemetry:ManagementSecret` and `Telemetry:IngestionEndpoint`. The
  management secret belongs on the private control path.
- **Application export.** For the API's independent exporter set
  `Telemetry:Export:Endpoint`, `Telemetry:Export:Credential` and authorized
  `Telemetry:Export:Environment` and `Telemetry:Export:Release` values.
  Use the application credential and a trusted HTTPS ingestion origin.
  [IndependentTelemetry](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.ServiceDefaults/IndependentTelemetry.cs)
  sends bounded HTTP batches of logs and spans and derives
  `wallow_request_duration_milliseconds` from server spans. This path does
  not relay all the standard meter data below. Check for drops and failures.
- **Deployment wiring.** Use double underscores for .NET environment
  variables. Explicitly supply these settings to the API process through
  your deployment configuration. The production template does not map
  them from `docker/.env.production`. Keep credentials out of browser
  configuration and diagnostics.

### Performance considerations

[Service defaults](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.ServiceDefaults/Extensions.cs)
configure `ParentBased` sampling with a `TraceIdRatioBased` root sampler.
`OpenTelemetry:TraceSamplingRatio` defaults to `1.0`. Production Compose maps
`OTEL_TRACE_SAMPLING_RATIO` with a default of `0.1`. The ratio controls new
root decisions while child spans honor their parent's sampling decision.
Numeric values are clamped to 0–1. Missing, malformed or NaN values fall
back to full root sampling. Watch collector load, retention and cost when
raising the ratio.

When `Telemetry:Export:Endpoint` is configured, service defaults also select
`AlwaysOnSampler` for the independent path on the same tracer provider.
Standard OTLP export can remain active if its endpoint is set. Check both
destinations for increased volume or duplicate export. Sampling alone
does not guarantee delivery.

## Structured logging and tracing

[API startup](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Program.cs)
configures Serilog console output, log context, module enrichment and
sensitive-data handling. The independent sink takes precedence over the
standard Serilog OTLP sink. Otherwise `OpenTelemetry:EnableLogging` gates
the sink configured with `OpenTelemetry:OtlpEndpoint` plus `/v1/logs`.
The base setting is false and Development enables it. The base endpoint
uses `localhost:4318`, which inside the API container refers to the API
container itself. Check the effective protocol and endpoint of the logging
sink separately from the standard trace and metric exporter.

Use structured message templates and stable, bounded dimensions such as
module, route template and outcome. Exclude credentials, signed URLs,
tokens, raw request bodies and personal information. Avoid per-user and
per-request metric labels. Log failures once where actionable context
is available.

## Metrics

### Wolverine runtime metrics

The standard metrics provider subscribes to `Wolverine:*` for the runtime
meter, including `wolverine-dead-letter-queue`. A rising counter identifies
new dead letters. Compare the rate with current depth to distinguish a
new failure from an old backlog.

### Dead-letter queue observability

- [WolverineDeadLetterQueueHealthCheck](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/HealthChecks/WolverineDeadLetterQueueHealthCheck.cs)
  reads message-store counts and records `wallow.messaging.dead_letter_queue.depth`.
  A nonempty queue gives `Degraded` on `/health`. A failed query is `Unhealthy`.
  The `wolverine-dlq` check is excluded from `/health/ready`.
- `HealthCheckMetricsPublisher` records `wallow.healthcheck.status` by
  `check_name`. Healthy is 1. Both degraded and unhealthy are 0.
- Review Wolverine errors and the original exception before considering
  [message replay](troubleshooting.md#4-messaging-issues). Check for partial
  side effects and duplicate delivery.

### Custom Instruments in the Codebase

The following names use the default `Wallow` meter prefix.

| Instrument | Kind | Meter | Recorded by |
|-----------|------|-------|-------------|
| `wallow.messaging.messages_total` | Counter | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.message_duration` | Histogram (ms) | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.domain_events_published_total` | Counter | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.dead_letter_queue.depth` | Gauge | `Wallow.Messaging` | `WolverineDeadLetterQueueHealthCheck` |
| `wallow.cache.hits_total` | Counter | `Wallow.Cache` | `InstrumentedDistributedCache` |
| `wallow.cache.misses_total` | Counter | `Wallow.Cache` | `InstrumentedDistributedCache` |
| `wallow.requests_authenticated_total` | Counter | `Wallow.Identity` | `IdentityModuleTelemetry` |
| `wallow.healthcheck.status` | Gauge | `Wallow.Health` | `HealthCheckMetricsPublisher` |

### Exporting Custom Instruments

The shared [Diagnostics](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Shared/Wallow.Shared.Kernel/Diagnostics.cs)
class exposes a meter and activity source plus `CreateMeter` and
`CreateActivitySource` helpers. `ConfigureOpenTelemetry` registers the
bare `Logging:NamespacePrefix` and its `prefix.*` pattern for both metrics
and traces. It also registers the memory cache and Wolverine meters,
ASP.NET Core and HTTP client instrumentation, and runtime and process
metrics. The ordinary OTLP exporter requires `OTEL_EXPORTER_OTLP_ENDPOINT`.

Use static, long-lived instruments under the configured prefix. Exercise
the operation, check the generated measurements or spans and verify the
collector and backend separately. An absent span can reflect a disabled
source, parent sampling, a rejected batch or retention. Cache hit and miss
metrics cover the instrumented cache interface, excluding direct Valkey
calls. See [custom instrument tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/CustomInstrumentExportTests.cs)
and [sampler tests](https://github.com/bc-solutions-coder/wallow/blob/main/api/tests/Wallow.Architecture.Tests/TraceSamplerConfigurationTests.cs)
for the registration checks.
