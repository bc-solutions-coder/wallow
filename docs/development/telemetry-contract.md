# Telemetry for a Wallow fork

Start with one request. Give the server a stable name, select a destination and confirm a new log, trace and metric arrived. For a Docker installation see [deployment modes](../operations/deployment.md#choose-an-observability-mode). For a separate registered installation see [operating the independent stack](../operations/observability.md#independent-stack).

## Choose one destination per process

| Input | Result |
|---|---|
| No destination, or `OTEL_SDK_DISABLED=true` | No OTLP exports. Local logging remains available. Explicit disablement wins. |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | Direct export. All three signals default to `otlp`. Set any of `OTEL_LOGS_EXPORTER`, `OTEL_TRACES_EXPORTER` or `OTEL_METRICS_EXPORTER` to `none` to disable that signal. |
| Aspire AppHost | The API uses the endpoint and authentication from Aspire. Auth and Web use the separate development Alloy receiver at `localhost:4318`. Start that pair to see Node data in Grafana. |
| A registration from Wallow | Use the complete four-value server block below. The private gateway authenticates and supplies registration, application and service identity. |

Set these variables on the **server process** to test a local collector. Change the service name for each service. Each process generates a fresh opaque instance ID. Never set an instance ID in a shared image.

```dotenv
OTEL_SERVICE_NAME=wallow-web
OTEL_RESOURCE_ATTRIBUTES=service.namespace=wallow,service.version=1.0.0,deployment.environment.name=development
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4318
OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
OTEL_TRACES_SAMPLER=parentbased_traceidratio
OTEL_TRACES_SAMPLER_ARG=1
```

The HTTP exporter appends one signal suffix such as `/v1/logs`. Provide a base URL. Keep per-signal settings consistent with the same receiver and protocol. Node uses HTTP/protobuf. The API also accepts explicit `grpc` for direct or Aspire export, normally on port 4317. An existing collector can translate protocols or split signals upstream. A Grafana UI URL cannot receive these requests.

Use HTTPS and the runtime's CA trust store. Add private CA certificates to the API image trust store and provide a mounted PEM file via `NODE_EXTRA_CA_CERTS` for Node. Never disable certificate validation. Loopback HTTP works locally. Reserve `WALLOW_OTLP_ALLOW_HTTP=true` for an isolated private network. For authenticated direct export, mount a separate read-only file per service and set `WALLOW_OTLP_HEADERS_FILE` to its container path. The file is a JSON object up to 16 KiB, for example `{"Authorization":"Bearer <token>","X-Scope-OrgID":"<tenant>"}`. Use a secret manager to write the real file. Avoid inline headers alongside it. The exporter rejects redirects. A network failure never selects another destination.

For a registration, omit the direct endpoint and header settings. Use a different credential for each registered application.

| Server setting | Node | .NET |
|---|---|---|
| Ingestion base | `WALLOW_TELEMETRY_ENDPOINT` | `Telemetry__Export__Endpoint` |
| One-time credential | `WALLOW_TELEMETRY_CREDENTIAL` | `Telemetry__Export__Credential` |
| Allowed environment | `WALLOW_TELEMETRY_ENVIRONMENT` | `Telemetry__Export__Environment` |
| Release | `WALLOW_TELEMETRY_RELEASE` | `Telemetry__Export__Release` |

Use an enabled environment from the registration, one of `development`, `test`, `staging` or `production`, and a short release identifier such as `2026.12.30-1`. The gateway enforces membership. The API's `Telemetry__ControlEndpoint`, `Telemetry__ManagementSecret` and `Telemetry__IngestionEndpoint` configure provisioning separately. Never give the management secret to producers. Server credentials grant ingestion only.

Call `checkTelemetryConfig()` from `@bc-solutions-coder/telemetry/server` or `Wallow.ServiceDefaults.TelemetryOptions.Resolve(configuration)` for strict validation before deployment. An incomplete or conflicting host configuration produces a safe diagnostic and disables export. Connectivity is checked separately. Check startup mode, service, protocol, environment, version and sampler without printing environment dumps.

## Extend an existing host

- In Node, reuse the worker's `telemetry.server.ts` instance and the active OTel context. Use `telemetry.instrument(handler, {route: "/items/{id}"})` at a new HTTP entry point, `telemetry.fetch` for outbound calls and `telemetry.trace` for work such as jobs. The Start middleware already covers app requests. A Nitro close hook drains each worker. The SDK proxy's optional `fetch` runs once per attempt. Pass through the original peer request.
- In .NET, `Wallow.ServiceDefaults/Extensions.cs` owns provider configuration. Use `Diagnostics.CreateActivitySource`, `Diagnostics.CreateMeter` and named `ILogger` events in modules. Subscribe to the bare prefix and its children. Keep `Logging:NamespacePrefix` aligned with a fork's diagnostics source. Let framework instrumentation measure each request once. Npgsql and Wolverine already provide dependency and message spans.
- On a registered Web host use `WALLOW_TELEMETRY_PUBLIC_ORIGIN` or the configured OIDC redirect origin. Auth requires an explicit public origin. The page receives only a same-origin route, `/bff/telemetry` or Auth's base path plus `/telemetry`. The relay resolves the current session on the server. Without the registered relay the browser keeps the existing log ingest route. Never initialize both transports on a page.

### Trace trust and privacy

[Issue 245](https://github.com/bc-solutions-coder/wallow/issues/245) calls for full registered capture. By default every new registered root is recorded. Parent-based sampling preserves a trusted upstream `00` as well as `01`. Direct development also defaults to 1. Production direct Compose defaults to 0.1. Metrics and logs remain independent of the trace sampling decision.

For the API, configure `WALLOW_OTLP_TRUSTED_PROXIES` only with exact IP addresses of hops that enforce this same policy. The SDK proxy removes Origin. The API starts a separate trace for the BFF hop by default. For an end-to-end BFF trace, assign a stable private address to that worker and add its actual socket address to this list. Never trust a shared ingress address that forwards arbitrary headers. `WALLOW_OTLP_OWNED_ORIGINS` lists exact origins for the API. The Node hosts derive owned origins from fixed deployment URLs. Caller-controlled baggage, sampling flags and tracestate confer no authority at public ingress. Only the designated first-party inquiry POST retains browser IDs with a new local sampling decision. Default-follow browser requests carry no trace headers. Wallow request IDs and OTel IDs serve different purposes.

Keep route templates, stable event names, bounded error classes and typed counts. Do not record raw paths, queries, SQL, cookies, headers, email addresses, inquiry content or exception messages. Only the validated server session may supply approved internal identity fields. Never use these as metric or Loki index labels. Extend both the producer allowlist and receiver tests when adding a field. Check the decoded payload and the stored record. The collector is a second filter.

## Signal catalog v1

This catalog describes the `0.2.0` telemetry candidate and the matching API. Version the catalog when changing meanings, dimensions or units. Coordinate queries and fixtures with the producers. Use [the first inquiry](../getting-started/observability.md) as a baseline.

**Resource identity** includes `service.name`, `service.namespace`, `service.version`, `deployment.environment.name` and an opaque per-process `service.instance.id`. Registered identity comes from the gateway. Treat the instance as a writer identity and aggregate replicas in queries. Avoid adding identity, trace IDs, release strings or URLs as instrument dimensions.

**Capture and retention** in the independent stack follow these rules. L denotes an event in Loki with 14 days configured. T denotes a sampled span in Tempo with seven days configured. M denotes a metric in Prometheus with a 30-day or 8 GB limit, whichever reaches its limit first. Logs and metrics do not depend on trace sampling. Browser delivery is best effort. Retention needs [operator verification](../operations/observability-validation.md). The local LGTM container is disposable. Centralized retention belongs to the selected backend.

| Producer and owner | Record and meaning | Allowed fields or dimensions | Where to look |
|---|---|---|---|
| API and Node host maintainers, HTTP boundary | M `http.server.request.duration`, cumulative histogram in seconds, once per completed request | Method, matched route, status code, scheme and bounded error type where provided | Wallow SLO Monitoring, Application overview |
| Host maintainers, inbound and outbound HTTP | T server or client request, elapsed time per hop | Method, route template, status code and error type. Omit unmatched paths. | Tempo and Application investigation |
| Inquiries, `InquiriesController` | T `inquiry.submit` and L `inquiry.submitted` on success | Outcome on the span. The event carries trace context. No form fields. | Tempo and Loki, Server logs and trace links |
| Inquiries, `InquiryTelemetry.Complete` | M `inquiry.submissions`, one attempt after authorization | `outcome` in `accepted`, `rejected`, `cancelled`, `failed` | Prometheus Explore, group by outcome |
| API platform, Npgsql and Wolverine | T `db.query` and `messaging.process` for database and message work | System, operation, message type and module. Exclude SQL, arguments and message content. | Tempo trace tree and linked spans |
| API platform, messaging middleware and health checks | M `wallow.messaging.messages_total` in messages, `wallow.messaging.message_duration` in ms, `wallow.messaging.dead_letter_queue.depth` in envelopes | Message type, module and status for processing. Depth has no per-message key. | Prometheus Explore and the API health check |
| Host maintainers, exception boundary | L `exception.unexpected` or `application.failure.handled` | Severity, safe exception class, code location and bounded status. Drop messages and request data. | Application investigation, Unexpected failures |
| Web and Auth, registered browser relay | T `browser.request` and L Faro logs, errors and performance measurements | Approved timings and event keys. The relay stamps validated session context outside indexed labels. | Application investigation, Browser logs, errors and performance |
| Operators, gateway and collector | M `wallow_gateway_requests_total` in requests, `otelcol_exporter_queue_size` and `otelcol_exporter_queue_capacity` in queue units | Status or collector exporter identity. Never credential IDs. | Observability stack health |
| Operators, freshness probe | Synthetic writes and read-back age in seconds for L, T and M | Signal and bounded result. A missing scrape is unknown. | Application overview, Last successful synthetic signal age |

### Extend the inquiry example

In .NET, `api/src/Modules/Inquiries/Wallow.Inquiries/Features/SubmitInquiry/InquiryTelemetry.cs` owns long-lived instruments. The controller starts the operation, logs a named success once and calls `Complete` in `finally`, including when tracing was sampled out. Follow that pattern for another module. Use the existing `Diagnostics` factories in `Wallow.Shared.Kernel`.

```csharp
private static readonly ActivitySource Source = Diagnostics.CreateActivitySource("Inquiries");
private static readonly Meter Meter = Diagnostics.CreateMeter("Inquiries");
private static readonly Counter<long> Submissions = Meter.CreateCounter<long>("inquiry.submissions");
```

With `Logging:NamespacePrefix=Orchard` the scope becomes `Orchard.Inquiries`. The instrument name stays stable. The provider subscribes to the prefix and its children. Configure the prefix before any static instrument is created and set `OTEL_SERVICE_NAME=orchard-api` independently. For new dimensions, update the SDK view and test the decoded output before adding panels.

In Node, copy `packages/telemetry/scripts/fork-example.mjs` into the consumer as shown in the [registration example](../getting-started/observability.md#register-a-server-and-browser). Import it after startup. The feature requests `trace.getTracer("orchard.inquiries")` and `metrics.getMeter("orchard.inquiries")` from `@opentelemetry/api`, starts an active span, logs a bounded event and increments the counter once. Pass a boolean outcome only. The example emits `inquiry.rejected` for a rejected attempt.

If the host already runs the official Node SDK, keep its providers and shutdown hook. Inject the host logger into `submitInquiry`. For an uninstrumented Node host, call `initializeTelemetry` once, inject `telemetry.logger` and await `telemetry.shutdown()` at exit. Never start a second SDK in the feature. Run `./scripts/check-telemetry-artifact.sh` for both variants, the disabled case and a browser check against an isolated npm install.

For a bundled fork query `sum by (outcome) (inquiry_submissions_total{job=~"(.*/)?orchard-api"})`. The registered stack instead promotes `service_name` and `service_namespace`. Select the gateway-assigned name and namespace there. Neither extension requires a collector configuration change.

Normal success and server 4xx stay Unset. Client 4xx and HTTP 5xx indicate errors. Avoid recording the same failure again at an outer boundary. The finite duration boundaries in seconds are 0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2, 2.5, 5, 7.5 and 10. Budget 18 Prometheus series per label combination per replica including infinity, count and sum. Compare services separately. Use count rates for traffic, a 5xx count fraction for failures, bucket rates for percentiles and the 2-second bucket for the objective.

## Why there is still adapter code

The SDK owns span creation, context, logging, aggregation and serialization. Wallow adds limits at the export boundary. The JS 0.303.0 stock exporter characterization exceeded the gateway's 1 MiB limit and its callback omitted rejected item counts. The JS processors use upstream OTLP transforms. The OpenTelemetry .NET exporters (version 1.22) supply the wire format and HTTP request limits. The processor and HTTP handler add admission, response classification and shared shutdown accounting. Protocol definitions used by the build live under `tests/observability/otlp`. Keep that directory in Docker build contexts. Remove the adapters when the public SDK hooks can pass the same wire, loss and shutdown fixtures.

The target is 1 MiB per encoded request, 8 MiB shared encoded queue and retry budget per server, and five seconds per export or total shutdown. This is not a cap on process memory. The registered browser path uses a 48 KiB batch and 256 KiB queue. A positive acknowledgement is receiver acceptance. Only a read from a store proves persistence. Do not retry partial success or permanent 4xx. Treat lost responses as unknown delivery. A retry after disconnection may duplicate data. Use Node `stats()` or .NET `TelemetryDelivery.Snapshot()` privately to inspect attempts, rejected items, overflow, expiry, retries, unknown outcomes, bytes and oldest age.

## Verification matrix

| Check | Evidence |
|---|---|
| Resolver and authenticated direct export | Build both apps, then run `python3 scripts/ci/observability-hosts.py`. It starts local production entry points and checks protobuf, per-process headers, all signals, logs only, explicit disablement and registered Faro origin checks. |
| Packaging, crash delivery and isolation | Run `scripts/check-telemetry-artifact.sh` with the approved package registry and a disposable receiver. |
| Sampling and metric invariance | Run the telemetry workspace tests and `./scripts/run-tests.sh api`. Compare the decoded request counts at sampling ratios 0 and 1. |
| Compose and dashboard queries | Run `python3 scripts/ci/observability-compose.py --live` and `python3 docker/observability/verify-dashboard-queries.py`. Both use disposable projects or containers. |
| Registered cross-app path | On the disposable seeded fixture, configure a local delivery sink, full sampling, an approved browser origin and the trusted Node peer. Set `E2E_TELEMETRY_LOCAL_DELIVERY=true`, `E2E_TELEMETRY_GRAFANA` and a read-only `E2E_TELEMETRY_GRAFANA_TOKEN` in the runner. Run `pnpm --filter ./apps/wallow-web test:e2e:cross-app inquiry-observability`. Set `E2E_TELEMETRY_TOPOLOGY=caddy` when `/api/*` goes straight to the API. |
