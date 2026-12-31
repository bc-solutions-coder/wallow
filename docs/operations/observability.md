# Observability Guide

Start with [Trace your first inquiry](../getting-started/observability.md) and the [versioned signal catalog](../development/telemetry-contract.md#signal-catalog-v1). For an installation, choose a [Docker mode](deployment.md#choose-an-observability-mode). For a fork, start with the [server and browser contract](../development/telemetry-contract.md).

## Choose the destination

| Destination | Setup |
| --- | --- |
| Development | [Start the local collector](#local-development) alongside Aspire, or use the standalone servers to see all three in Grafana. |
| Existing OTLP endpoint | Choose [centralized mode](deployment.md#choose-an-observability-mode) with your collector's URL and credentials. |
| Grafana beside one installation | Choose bundled mode for evaluation. Grafana binds to loopback. |
| Private shared storage and registered applications | Provision the [independent stack](#independent-stack). |
| Console logging only | Leave the packaged deployment in disabled mode. |

The API and both Node hosts send logs, traces and metrics via the OpenTelemetry SDKs. With a bundled receiver, Alloy forwards to Loki, Tempo and Prometheus inside LGTM. An existing collector can receive the same signals directly. Registered integrations send through the authenticated gateway and can enable browser telemetry via a same-origin relay.

## Structured Logging with Serilog

### Configuration

Serilog handles API bootstrap and console formatting. The official OpenTelemetry logging provider exports approved `ILogger` records. Use a stable named EventId and typed fields. Do not add a second exporter in Serilog.

### Log Level Configuration

Log levels are configured in `appsettings.json` (base) and `appsettings.Development.json` (overrides for local development). The base configuration uses Serilog overrides:

```json
{
  "Serilog": {
    "MinimumLevel": {
      "Default": "Information",
      "Override": {
        "Microsoft.AspNetCore": "Warning",
        "Microsoft.EntityFrameworkCore": "Warning",
        "Wolverine": "Warning"
      }
    }
  }
}
```

Development defaults to Debug for `Logging:LogLevel:Default`. Export requires a configured destination. Check the logging provider level separately from the Serilog console level. Use named events with safe typed fields. Request IDs and trace IDs have different roles in [request correlation](request-correlation.md).

## OpenTelemetry Tracing

### Configuration

Use one parent-based sampler and the resolver in ServiceDefaults. For the signal selection and release settings see [Telemetry for a fork](../development/telemetry-contract.md).

### Auto-Instrumentation

ASP.NET Core and HttpClient produce HTTP spans. Npgsql supplies database spans. Wolverine supplies processing spans. Use the ActivitySource prefix for module operations. Avoid a second EF Core database span around the same query.

### Trace Propagation

Use W3C trace context for trusted internal hops. ServiceDefaults filters inbound context before the server activity starts and checks the configured destination on outbound hops. Use trusted application configuration for those addresses. Never use an arbitrary incoming Host header as an allowlist.

### Adding Custom Spans

Use [the inquiry module example](../development/telemetry-contract.md#extend-the-inquiry-example). A source created by a module under the configured prefix is already subscribed. A missing activity is normal for an unsampled operation. Keep measuring attempts even when the activity is absent.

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

Instrumentation primitives live in the static `Diagnostics` class at
`api/src/Shared/Wallow.Shared.Kernel/Diagnostics.cs`:

- `Diagnostics.Meter` — the shared `Meter` (name defaults to `"Wallow"`)
- `Diagnostics.CreateMeter(moduleName)` — creates `"Wallow.{moduleName}"`
- `Diagnostics.CreateActivitySource(moduleName)` — creates `"Wallow.{moduleName}"`
- `Diagnostics.Initialize(prefix)` — lets a fork swap `"Wallow"` for its own prefix; must be called
  before any telemetry is emitted, and it rebuilds the messaging instruments under the new prefix

Selected standard module instruments with the default prefix include the following.

| Instrument | Kind | Meter | Recorded by |
|-----------|------|-------|-------------|
| `inquiry.submissions` | Counter | `Wallow.Inquiries` | `InquiryTelemetry.Complete` |
| `wallow.messaging.messages_total` | Counter | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.message_duration` | Histogram (ms) | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.domain_events_published_total` | Counter | `Wallow.Messaging` | `WolverineModuleTaggingMiddleware` |
| `wallow.messaging.dead_letter_queue.depth` | Gauge | `Wallow.Messaging` | `WolverineDeadLetterQueueHealthCheck` |
| `wallow.cache.hits_total` | Counter | `Wallow.Cache` | `InstrumentedDistributedCache` |
| `wallow.cache.misses_total` | Counter | `Wallow.Cache` | `InstrumentedDistributedCache` |
| `wallow.requests_authenticated_total` | Counter | `Wallow.Identity` | `IdentityModuleTelemetry` |
| `wallow.healthcheck.status` | Gauge | `Wallow.Health` | `HealthCheckMetricsPublisher` |

`WolverineModuleTaggingMiddleware` times each delivery and records its count and duration with
`message_type`, `module` and `status`. For an integration event, `module` and the `wallow.module`
span tag name the event source. For example, both Identity deliveries of
`ClientBrandingUpdatedEvent` report `Branding`. A separate counter tracks messages implementing
`IDomainEvent`, tagged with `event_type`.

### Exporting Custom Instruments

The prefix and its wildcard are already registered in `Wallow.ServiceDefaults/Extensions.cs`. Add a meter view with approved dimensions alongside the producer. Verify a decoded export and the resulting Prometheus names. Do not add a second provider.

## Local Development

### Starting the Observability Stack

Use the [developer guide](../getting-started/developer-guide.md#optional-telemetry)
to start Alloy and Grafana for your local mode. Check [local services](../getting-started/developer-guide.md#local-services)
for the receivers and sign-in details. Aspire routes the API to its dashboard and
Web and Auth to Alloy. To send all three servers to one destination, follow
[Trace your first inquiry](../getting-started/observability.md). A standalone
server without a destination keeps local logging.

### Accessing Grafana

Open **Explore** in Grafana. Select Loki for logs, Tempo for traces or Prometheus
for metrics.

### Pre-configured Dashboards

Wallow includes four pre-configured dashboards in `docker/grafana/dashboards/`, mounted into the
`grafana-lgtm` container by `docker/grafana/provisioning/dashboards/dashboards.yml`:

| File | Dashboard | What it shows |
|------|-----------|---------------|
| `aspnetcore-otel.json` | ASP.NET Core | Request rate and duration, error rate, active connections, unhandled exceptions, HTTP protocol and scheme breakdowns |
| `dotnet-runtime.json` | Dotnet Runtime Metrics | GC collections, pause time, heap size and fragmentation, thread pool, JIT, CPU, loaded assemblies |
| `module-overview.json` | Wallow - Module Overview | Request rate, 5xx rate, and P95 latency grouped per module, plus a recent-traces panel |
| `slo-monitoring.json` | Wallow SLO Monitoring | Availability and latency objectives (P99 < 500ms API, P95 < 2000ms transactions, P99 < 1000ms SSO login) |

All four query only the built-in ASP.NET Core and .NET runtime metrics — none depends on a custom
Wallow instrument. Module Overview in particular does not read the `wallow.module` span tag; it
derives its `module` label with a Prometheus `label_replace` over the `http_route` label of
`http_server_request_duration_seconds`, matching `/v[0-9]+/([^/]+)/.*`. Only routes shaped like
`/v1/{module}/...` are attributed to a module; anything else falls outside the grouping.

Access dashboards at: **Dashboards** > **Browse** > Select dashboard

### Viewing Traces in Tempo

1. Go to **Explore** > Select **Tempo**
2. Search options:
   - **By Trace ID**: Paste a trace ID from logs or error responses
   - **By Service**: Filter by `service.name = "wallow-api"`
   - **By Span Name**: Search for specific operations

Example TraceQL query:
```
{ resource.service.name = "wallow-api" && span.http.response.status_code >= 500 }
```

### Exploring Logs in Loki

Use a service label to find the API and restrict the window. For a trace lookup replace the example with the 32-character trace ID.

```logql
{service_name="wallow-api"} | trace_id="0123456789abcdef0123456789abcdef"
```

### Correlating Logs and Traces

A sampled active span supplies both IDs on exported records. In the independent stack use Grafana's derived trace link from a matching log and the Loki link in Tempo. A sampled-out trace may still have associated log records.

## Production Configuration

### OTLP Endpoints

See [deployment modes and rollback](deployment.md#choose-an-observability-mode). The bundled collector accepts HTTP/protobuf on the private network. Existing collectors require the operator's ingestion URL, protocol and credentials. Never direct ingestion at the Grafana UI.

### Performance Considerations

Use `OTEL_TRACES_SAMPLER_ARG` for root probability. Compare HTTP rates and failures per service using duration histogram counts. Sampled spans cannot provide a request denominator. Inspect queue age, losses and TSDB series before changing limits.

### Independent stack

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
- **Application export.** Supply the registered server settings from the
  [telemetry contract](../development/telemetry-contract.md). Use a private
  credential per application. Keep credentials out of browser configuration.
- **Deployment wiring.** Supply these settings to the API process through
  your deployment configuration. Use double underscores for .NET variables.
  The production template does not map registration settings automatically.

Use `docker/observability/README.md` for preparation and registration. In that directory run `python3 setup.py --project NAME --provision-freshness` after query and ingestion are healthy. Run the `freshness` service with its profile. The one-shot check is `docker compose -p NAME --env-file .env -f compose.yml run --rm --no-deps -T freshness --once`. Keep the management file exclusive to provisioning. Long-lived probes have only their ingestion credential and private store access.

| Symptom | First action |
|---|---|
| No traffic on one service, other canaries fresh | Check the producer mode, service identity, last request and private process counters. Missing telemetry alone does not establish zero traffic. |
| Queue bytes or oldest age rising | Check timeouts, 429s and collector capacity. Inspect accepted, rejected, dropped and unknown counts by signal. |
| Authorization failures or pending revocations | Check environment, release, activation and credential rotation. Inspect reconciliation lag. Oldest observed revision age is a lower bound after a restart. |
| Collector queue above 80% for five minutes or sustained drops | Check backend readiness, disk and downstream refusal counters before increasing queue size. Inspect the separate Faro writer. |
| Three consecutive failed one-minute canaries | Check the probe scrape first. Then compare each affected backend's readiness and time to query. Missing probe input is unknown. |
| Storage above 80% or 90% | Check mount and per-service quota, WAL and compaction. At 90% reduce ingestion and arrange space. Never remove a live WAL. |

These are initial operator thresholds. Validate missing input, sustained failure and recovery before enabling notifications. See [capacity and recovery checks](observability-validation.md).

## Troubleshooting

Start with one fresh synthetic request. Compare the server's configured destination, its local acknowledgement counts and an independent query. Inspect safe counters privately. Keep request bodies, header files and raw logs out of tickets.

| Symptom | Check and recovery |
|---|---|
| No signal or only console output | Confirm the startup mode, service, signal selectors and receiver base. Check DNS, TLS trust, delivery stats, the SDK shutdown hook and the receiver response. A disabled exporter needs an explicit destination. |
| Logs missing | Check the named event and the provider level. Filter by the actual service and expand the time window. The bootstrap console is separate. |
| Trace missing | Check the root probability and trusted parent decision. Search Tempo by ID. For a split trace check the actual proxy peer, owned origin and redirect policy. |
| Empty filters or missing histogram | Reset to **All**, then compare the last hour with the request time. Inspect raw counts before rates. Bundled metrics use `job`, private metrics use `service_namespace` and `service_name`. Look for the matched route and an enabled meter. No series means unknown. |
| HTTP 401 or 403 | Verify the selected destination, credential scope, registration activation, environment, rotation deadline and relay origin. Reissue a lost credential through the UI. Avoid retrying a permanent denial. |
| HTTP 413 | Check the encoded payload. The registered server limit is 1 MiB and browser batches are 48 KiB. Reduce fields or batch size. Split on record boundaries and investigate oversized single items. |
| HTTP 429 | Check quota, concurrent sends and other producers. Respect `Retry-After`, reduce load and watch drops and queue age. Never replay a partially accepted batch. |
| Acknowledged but unavailable in storage | Run the private freshness probe or query the selected destination. Inspect Alloy queue occupancy, store readiness, failed writes, quota, WAL space and retention. Restore service and verify a new marker plus a historical one. |

## Adding Custom Business Metrics

Use the [executable extension](../development/telemetry-contract.md#extend-the-inquiry-example). Keep one counter per outcome set. Compare the default and filtered series in Explore before saving a panel. In the independent installation check the project-specific [validation and recovery guide](observability-validation.md) for the supported workload tests.

## Related Documentation

- [Developer Guide](../getting-started/developer-guide.md) - General development practices
- [Deployment Guide](deployment.md) - Production deployment including observability
- [Messaging Guide](../architecture/messaging.md) - Wolverine messaging model and module tagging
- [Logging](../development/logging.md) - The frontend half: browser log batches, the app-server
  ingest handler, and how they reach the same collector
