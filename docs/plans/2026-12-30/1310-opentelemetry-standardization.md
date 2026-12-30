**status: active**

# Standardize OpenTelemetry across Wallow

A developer should be able to fork Wallow, submit an inquiry, find the request in Grafana, follow it through the API and notification worker, and add a business metric without writing an exporter. An operator should be able to tell a quiet service from a broken telemetry pipeline.

This plan covers the eleven findings from the review of [9d6e807](https://github.com/bc-solutions-coder/wallow/tree/9d6e807f9f221606faf66ca434a0963cfafa5c36). It extends [the observability specification](https://github.com/bc-solutions-coder/wallow/issues/245) and [the accepted end-to-end scenarios](https://github.com/bc-solutions-coder/wallow/issues/240). All work below is proposed. Check each box only after recording the evidence described in that step.

## Delivery map

**Start with steps 1 and 2.** They establish reproducible tests and fix misleading dashboards immediately. Steps 3 and 4 establish the shared contract. Build both runtime changes in step 5 against those fixtures. Land the HTTP metric change, consumers and dependent dashboard together. Wallow is pre-release, so remove superseded paths in the same change. Keep each merged revision runnable.

| Step | Deliverable | Depends on | Primary area |
|---|---|---|---|
| 1 | Recording receiver and SDK trials | None | Test infrastructure |
| 2 | Correct default dashboard and error rates | 1 | Grafana |
| 3 | Configuration, privacy and sampling contract | 1 | Host startup |
| 4 | Bounded OTLP delivery and gateway responses | 1, 3 | Platform |
| 5 | SDK-backed Node and .NET signals, HTTP dashboard | 2, 3, 4 | Both runtimes |
| 6 | Browser, bundled apps and background work | 5 | Applications |
| 7 | Replica-safe storage and operator diagnostics | 4, 5 | Alloy and storage |
| 8 | Capacity, outages and recovery | 6, 7 | Operations |
| 9 | Fork guide, examples and release checks | 6, 7, 8 | Developer experience |

Draft the examples in step 3 and run them throughout. Step 9 publishes verified instructions. Steps 6 and 7 can proceed independently. MCP and CLI work, customer access to Grafana and horizontal scaling of the SQLite gateway are outside this plan.

## What belongs where

| Component | Use upstream behavior | Wallow owns |
|---|---|---|
| .NET 11 | `ActivitySource`, `Meter`, `ILogger`, OpenTelemetry hosting, providers, views, processors, exporters | One composition root in `Wallow.ServiceDefaults`, module conventions, safe fields, deployment settings |
| Node 24 | `@opentelemetry/api`, Node SDK, async context, W3C propagation, metric reader, log and span processors, OTLP exporters | Explicit setup in `@bc-solutions-coder/telemetry/server`, WHATWG handler and fetch adapters, event policy |
| Browser | Grafana Faro for browser errors, performance and compatible trace submission | Same-origin relay, authenticated context changes, safe URLs, bounded capture and private source maps |
| Gateway | OTLP/HTTP JSON and protobuf, native Faro JSON | Registration, authentication, revision checks, quotas, trusted headers, response forwarding |
| Alloy and stores | Collector processing and queues, Loki, Tempo, Prometheus, Grafana | Trusted attribution, secondary filtering, resource budgets, queries and operational proofs |

**One owner per process.** The host initializes and shuts down providers. Libraries request a tracer, meter or logger from the host and remain usable with telemetry disabled. An application with an existing OTel SDK uses its providers and explicitly supplied instrumentation hooks. It must opt into Wallow's gateway and privacy policy at its own composition root. Never silently install a second global provider, exporter or fetch patch.

## 1. Establish a baseline and prove SDK behavior

- [ ] Extend `api/tests/Wallow.Api.Tests/IndependentTelemetryTests.cs` and `packages/telemetry/src/server.test.ts` with a loopback OTLP receiver. Use shared synthetic cases and decoded expectations for both runtimes. Capture signal, URL, content type, encoded size, timestamps and safe request metadata. Decode protobuf with published OTLP definitions. Keep JSON fixtures for protocol interoperability. Never snapshot credentials.
- [ ] Reproduce 15 handled requests and one background operation in a single flush. The existing Node implementation issues 32 POSTs before logs. The per-registration limit is 10 POSTs/s with burst 20. Two POSTs per request consume that steady allowance at five requests/s before browser traffic, replicas or logs. Measure sustained capacity separately in step 8.
- [ ] Record the existing behavior for a trusted `00` parent, a partial rejection under HTTP 200, a 429 with `Retry-After`, two replicas, a healthy service with no 5xx series and the unfiltered dashboard. Introduce failing behavior tests with each fix. Avoid tests that preserve bugs or inspect source text.
- [ ] Run a minimal official SDK trial in each runtime before designing custom transport. Start from the versions pinned in `api/Directory.Packages.props`. Pin a mutually compatible JS API, Node SDK, metric, log and OTLP package set in the workspace catalog and lockfile. Record stability, provider ownership, retry defaults and supported configuration for those exact versions.

Start the JS trial with `@opentelemetry/sdk-node`, `@opentelemetry/sdk-metrics`, the compatible `@opentelemetry/sdk-logs` bridge and the official `@opentelemetry/exporter-{trace,metrics,logs}-otlp-proto` packages. Resolve the current supported span processor import from that version's documentation. On .NET start with `OpenTelemetry.Extensions.Hosting` and `OpenTelemetry.Exporter.OpenTelemetryProtocol` already referenced by ServiceDefaults. Keep experimental dependencies isolated. Do not rely on experimental disk queues or enable every auto-instrumentation by default.

**Exit evidence** — For each runtime and signal, demonstrate compression off, final paths and headers, byte limits, queue accounting including in-flight data, response visibility, retries, flush, cancellation and shutdown. Report each as supported, configurable or missing. Keep the smallest missing capability behind a tested adapter in step 4. A processor's record count does not establish its byte limit.

## 2. Repair dashboard defaults and error calculations

- [ ] In `docker/observability/dashboards/applications.json` set the required application namespace's All expression to `.+`. Confirm all six Loki panels have a non-empty matcher including Faro's `app_namespace`. Keep optional dimensions independently selectable. Test the bare dashboard URL before the filtered case in `packages/telemetry/scripts/browser-consumer.mjs`.
- [ ] In `docker/grafana/dashboards/aspnetcore-otel.json` calculate each error fraction from `_count`. Reserve cumulative `_bucket` series for latency distributions. In `slo-monitoring.json` fix both availability panels and both burn-rate windows. Apply the same service and environment filters to numerator and denominator.
- [ ] For grouped ratios calculate total rate `T` and 5xx rate `E` over identical groups. Use `(E or (0 * T)) / (T > 0)` after expanding the expressions. Preserve label matching. Show no traffic and missing collection as distinct states using independent freshness or scrape evidence. Never convert either state into 100% availability.
- [ ] Run query fixtures and rendered Grafana tests for All, single, multiple and browser-only selections. Include two services and releases. Assert both panel values and query errors. Use the labels actually present in each stack.

**Exit evidence** — One fast 200 and one slow 500 yield 50% errors, 100 successes with zero error series yield 100% availability, and idle or disconnected sources do not appear healthy. The default dashboard loads with no invalid selectors.

## 3. Set the configuration and data contract

### Select one destination

Use a single resolver per runtime. Infer the destination from complete settings so a registrant still copies the existing server block. Keep provisioning independent of the API's own telemetry. `Telemetry__ControlEndpoint`, `Telemetry__ManagementSecret` and `Telemetry__IngestionEndpoint` only configure the control path.

| Mode | Inputs | Expected behavior |
|---|---|---|
| Disabled | No destination, or explicit SDK disablement | No OTLP traffic, export timers or crash hooks. Keep local application logging. |
| Direct | `OTEL_EXPORTER_OTLP_ENDPOINT`, protocol, service name and resource attributes | All three server signals go to the configured collector. Local recipe uses HTTP/protobuf on 4318. Preserve explicitly configured .NET gRPC on 4317. |
| Aspire | SDK settings supplied by the AppHost | Honor its endpoint, protocol, resource and auth settings. Give the two JS hosts an explicit reachable destination. Document which UI receives each service. |
| Registered | Node `WALLOW_TELEMETRY_{ENDPOINT,CREDENTIAL,ENVIRONMENT,RELEASE}` or .NET `Telemetry__Export__{Endpoint,Credential,Environment,Release}` | All three server signals use the authenticated gateway. The browser has only a relay path. Full root capture by default. |

- [ ] Resolve explicit disablement first. Validate effective base and per-signal overrides, destination, protocol and authentication together. Reject conflicting or partial destinations before creating exporters. In optional host integration disable export with one safe diagnostic on configuration failure. Provide a strict configuration check for CI. A collector outage must never block application startup or a registration transaction.
- [ ] Update `Wallow.Api/Program.cs`, `appsettings*.json`, `Wallow.AppHost/Program.cs`, `packages/telemetry/src/configuration.ts`, both Compose files and their environment examples. Remove obsolete Serilog endpoint switches when step 5 lands. Move production Alloy addresses out of unconditional service environments into the bundled override. Test rendered Compose with and without the override. Never depend on a private DNS name in disabled mode.
- [ ] Keep explicit environment and release in deployed examples. Apply `service.name`, `service.namespace`, `service.version`, `deployment.environment.name` and one opaque `service.instance.id` per server process to every signal. Registered application, service and registration values come from the gateway. Validate environment membership and release syntax. Generate a fresh instance ID on restart and exclude machine, username and path metadata from automatic resource detection.
- [ ] Print a safe startup summary of mode, protocol, service, environment, release and sampler. Test disabled, direct, Aspire, registered, conflicting, incomplete and unreachable combinations against a real receiver. Verify one intended delivery path per signal and no secret output.

### Choose the Docker deployment independently of the application

Provide a single Compose invocation after initial environment setup. Use the full Wallow application Compose file as the base with one selected override. Keep the choice of Caddy or Pangolin independent of telemetry. Document the files in the deployment guide, pair configuration with examples and extend `scripts/check-env.sh`. Run the same application images in each case.

| Deployment | Starts beside Wallow | Routing |
|---|---|---|
| Existing central collector | No local observability services by default | Use an operator-supplied OTLP ingestion endpoint, TLS and server-side credentials. Prefer this when available. Provide an optional local Alloy forwarder only for protocol, authorization or filtering needs. |
| Bundled evaluation | Alloy and Grafana LGTM on the private Compose network | Automatically connect the apps, provision data sources and Wallow dashboards, and publish Grafana on loopback only. Use an explicit unique password and disable anonymous access. |
| Disabled | Neither service | Remove exporter settings. Local console logging remains available. |
| Wallow-managed central installation | Separate, persistent Compose project | Keep `docker/observability/compose.yml`, storage preparation, operator controls, registration and authenticated gateway independent of each app's lifecycle. |

A Grafana dashboard URL cannot receive OTLP. Document the required protocol, supported signals, tenant headers and authentication. A logs-only backend needs an explicit route for each remaining signal or an explicit decision to disable it. Make infrastructure container logs a separate opt-in source with redaction and deduplication. Never tail the same application event already exported through OTLP. Never fall back to another destination on network failure.

- [ ] Validate the rendered service list, endpoints, dashboard mounts and authentication for each mode. Run the entire app against a new bundled project and against a separately running collector, including an authenticated destination. Verify a fresh request by querying the selected stores. Switch modes using the same application images and verify that no new data reaches the old destination. Stop stale profile containers explicitly. Preserve external data and document local retention and restart behavior.
- [ ] Use a functioning readiness probe for the pinned Alloy image. Its current production check uses unavailable `wget` and `/ready` returns HTML. Test `/-/ready` from inside the container, verify Grafana rejects anonymous access and check data retrieval independently of process health. Include internal Compose names in proxy exclusions where needed.

A disposable check at `9d6e807` with a temporary bundled override verified both services healthy, four Wallow dashboards provisioned, HTTP 401 for anonymous dashboard search and a synthetic log, trace and metric queried through Grafana. An external override rendered without local observability services. The complete app, authenticated central destination and live switch remain acceptance tests.

### Trace decisions and privacy

- [ ] Configure exactly one parent-based sampler per server. Default the registered root probability to 1 and direct development to 1. Keep production direct Compose's configurable 0.1 default. Use the SDK's supported root probability sampler. Treat full capture as recording every new registered root. Continue trusted parent decisions including `00` without upgrading them. Record this interpretation of [#245](https://github.com/bc-solutions-coder/wallow/issues/245) in the contract.
- [ ] Define trust at the host ingress before the server span is created. Accept validated W3C context from configured internal hops. For a public browser on the designated first-party route preserve correlation while making sampling a local decision. Discard external sampling authority, arbitrary baggage and untrusted tracestate. Start a fresh root for other untrusted or malformed input. Test forged flags, zero IDs, concurrent requests and explicitly trusted `00` and `01` parents at root probabilities 0 and 1.
- [ ] Replace automatic tenant baggage in `TenantBaggageMiddleware.cs` with local request context. Check actual outgoing headers from ASP.NET, Node and browser, including redirects. Allow trace propagation only to explicitly owned destinations. Exercise the real automatic HttpClient propagator and every redirect, including cross-origin redirects. Keep Wallow request IDs distinct from trace and span IDs. Exclude exporter, relay and collector traffic from instrumentation.
- [ ] Define safe fields at creation and validate again before export. Include stable event keys, matched route templates, bounded operation names, typed counts and safe error classes. Exclude raw URLs and paths, query strings, credentials, cookies, request bodies, SQL, bind values, IPs, exception messages and identifying text. Keep bounded sanitized frames. Permit approved internal user and organization IDs only from validated server context on explicitly selected records. Never use these as metric or Loki index labels.
- [ ] Apply the same policy to `packages/logger/src/otlp.ts` callers, Serilog, SDK-generated attributes and events, span links, browser and relay. Recheck at Alloy, including the separate Faro log path. Use synthetic sensitive markers in nested values, unstructured messages, resource attributes and exception data. Inspect actual outbound payloads and stored records. Test anonymous, login, logout and organization changes.

**Exit evidence** — Publish a configuration test matrix, sample sanitized records for all three signals and results for owned and external test destinations. No control secrets, stale session fields or synthetic private markers survive.

## 4. Prove bounded delivery through the gateway

- [ ] Use the official OTLP/HTTP protobuf exporter for each server signal first. Send uncompressed data to exactly one `/v1/logs`, `/v1/traces` or `/v1/metrics` suffix. Supply the registered bearer credential, `X-Wallow-Environment` and `X-Wallow-Release` only on that destination. Reject redirects. Use HTTPS for remote producers, with HTTP limited to explicitly isolated development and internal test networks. Keep `/faro` on JSON.
- [ ] In `api/src/Wallow.TelemetryGateway/GatewayIngress.cs` retain authentication before reading the body. Preserve valid acknowledgement bodies, media types, status and bounded `Retry-After` from the collector. Return a safe protocol-compatible error instead of exposing backend details. Check the size again after rewriting Faro metadata. Never forward application credentials to Alloy.
- [ ] Update `scripts/check-browser-telemetry-consumer.sh` to pass OTLP bytes and content types both ways. Its test proxy currently labels that traffic as JSON. Update the JSON-only receiver in `scripts/check-telemetry-artifact.sh`. Keep control traffic JSON. Run both JSON and protobuf fixtures through the actual gateway, including an empty valid protobuf success.
- [ ] Batch spans and logs by signal, flush on time or size and aggregate metrics periodically. Keep the existing 1 MiB encoded request cap including framing, 8 MiB shared server export buffer including items in flight and retry, and five-second export and total graceful shutdown budgets. Preserve pending work on a periodic timeout. Count overflow, oversized items and expired work separately. Stagger periodic work across replicas.
- [ ] Use the SDK's bounded processors and exporter where the trial proves the limits. Reserve a share of the common byte budget per signal or use shared admission accounting. Include SDK queues in the calculation. Bound attributes, events, links and metric streams at source. Split oversized batches at record or data-point boundaries before sending. Preserve resource, scope, temporality and whole histogram points. Never truncate serialized bytes.
- [ ] If public SDK hooks cannot enforce a requirement, add only the missing admission, batching or response handling at a supported processor/exporter boundary. Reuse upstream serialization wherever available. Document the failed test, version and deletion condition. Avoid two buffering layers or nested retries. If a safe bound cannot be demonstrated, hold that runtime's cutover and report the gap.

| Receiver outcome | Required producer behavior |
|---|---|
| Full OTLP success | Count accepted records by signal. Track requests separately. Never imply backend persistence. |
| Partial success | Count the rejected spans, log records or data points. Count warning-only responses separately. Never retry partial success. Do not infer which item was rejected. |
| 429, 502, 503, 504 or transient network failure | One retry owner, capped exponential backoff with jitter. Honor valid Retry-After. If the delay exceeds the deadline, do not retry early. Count terminal losses. |
| Permanent errors including 400, 401, 403, 413, 415 | Stop retrying the rejected request. Record a bounded reason. Keep application responses unchanged. |
| Malformed acknowledgement, disconnect after write or forced exit | Report unknown delivery separately when observable. Preserve normal crash exit. Test duplicate risk without promising exactly-once delivery. |

- [ ] Extend `api/tests/Wallow.TelemetryGateway.Tests` and the existing `verify-gateway-seed.py`, `verify-gateway-query.py` and `verify-collector-boundaries.py` proofs. Send two registered applications through all signals with conflicting payload identity. Verify trusted attribution, missing-metadata drops, environment validation and private collector auth. Recheck one-time reveal, enable-later, persisted 24-hour rotation, pending revocation, tombstones and stale revisions through the Identity integration suite. A registrant gains ingestion access only.

**Exit evidence** — Test exactly 1 MiB, one byte above, an oversized single item, concurrent signals, a stalled backend and shutdown mid-flight. During a burst of 15 small requests and one job in one collection window, expect one span batch and one metric export when both fit and no logs are emitted. Test the actual endpoint with the gateway's 16 concurrent forwards, 10/s per registration with burst 20 and 50/s globally with burst 100. Do not raise quotas to make the tests pass.

## 5. Replace handwritten server telemetry

Build the following changes as separately reviewable commits with a single coordinated cutover. Update any fixture tied to the old wire format alongside its producer. Preserve `initializeTelemetry`, `instrument`, `trace`, `fetch`, `logger`, `flush` and `shutdown` as the simple entry points where they serve the new contract.

### Node

- [ ] In `packages/telemetry/src/server.ts` and `propagation.ts` replace custom trace IDs, header parsing and the private active span store with OTel API context, the SDK async context manager and W3C trace propagation. Use a Node SDK provider, batch span processor and periodic metric reader. Use explicit instrumentation for WHATWG handlers. Avoid double spans from simultaneous automatic HTTP or Undici instrumentation.
- [ ] Create SERVER spans for handled requests, CLIENT spans per outbound attempt and INTERNAL spans for `trace` work. A background operation must never increment HTTP counts. Record method, matched route and status with correct types. Use the method and template, for example `POST /work`. Preserve cancellation, streaming and redirect behavior. Capture thrown failures once and keep returned responses intact.
- [ ] Feed the maintained logger's safe structured records into the official JS logs bridge and batch processor behind a small version-pinned integration. Keep the browser root free of Node dependencies. Keep private logger code bundled. Externalize the shared public OTel API to avoid multiple copies and declare runtime dependencies in the packed manifest. Verify ESM import alone creates no listeners or network calls.
- [ ] Replace the per-item transport in `exporter.ts`. Keep `crash.ts` only for the bounded fatal-exit case the asynchronous SDK cannot finish. Clear hooks on shutdown. Suppress a second fatal record only after confirmed acceptance of the original. Partial rejection cannot identify the rejected item. Test a real child process, unchanged exit code, repeated initialization and two concurrent requests with distinct contexts.

### .NET

- [ ] In `api/src/Wallow.ServiceDefaults/Extensions.cs` configure one resource, tracing pipeline, sampler and meter provider. Select the destination independently of instrumentation. Register the actual ASP.NET Core 11 hosting and Kestrel instruments, HttpClient, runtime, process, memory cache, Wolverine, health and module meters. Check built-in support before adding packages. Verify the bare and wildcard source names with a renamed fork prefix.
- [ ] Use the official .NET logging provider for structured `ILogger` events. Keep Serilog console formatting and bootstrap logging. Ensure `UseSerilog` does not replace the OTel provider or send the same record twice. Route direct Serilog-only events intended for export through one safe bridge or migrate their call sites. Apply event classification and redaction before batching. Verify `GlobalExceptionHandler` and request middleware agree on handled versus unexpected failures.
- [ ] Replace the independent trace serializer with official SDK export including scope, links, events, typed attributes and Unset status. Remove `IndependentTraceExporter.cs`, `OtlpBatchContent.cs`, `IndependentTelemetry.cs` and `IndependentTelemetrySink.cs` once their bounded delivery and safe logging tests pass. Retain reusable privacy rules, migrate all references including proof fixtures and remove unused dependencies.

### Shared signal contract

| Signal | Semantics | Verification |
|---|---|---|
| HTTP duration | `http.server.request.duration` histogram in seconds, cumulative temporality for Prometheus. Use framework measurement once in .NET and one measurement per handled request in Node. | Include method, URL scheme, matched template where known, numeric status when available and bounded error type. Unknown routes never fall back to raw paths. |
| Trace status | Normal HTTP success stays Unset. Server 4xx normally stays Unset. Client 4xx and both sides of 5xx indicate errors. Distinguish intentional cancellation. | Verify 200, 400, 404, 500, throw and network failure. Keep a handled validation warning separate from a crash. |
| Application logs | Stable event name from a declared key or .NET EventId name, severity, trace and span IDs, bounded typed fields. | Two event kinds remain distinguishable. A single unexpected failure creates one canonical error record. |
| Jobs and modules | Preserve existing instrument names and units unless explicitly migrated. Keep background duration and failure counts independent of HTTP. | Verify `wallow.healthcheck.status`, `wallow.requests_authenticated_total`, messaging, a runtime metric and a custom module counter. |

- [ ] Use matching explicit HTTP boundaries in seconds for both runtimes, starting with `[0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2, 2.5, 5, 7.5, 10]`. The extra 2-second bucket represents Wallow's transaction objective. Query emitted labels before fixing panel expressions. Use rate of counts for throughput, count ratios for failures and `histogram_quantile` over bucket rates grouped by `le` and the selected service dimensions. Use the exact threshold bucket for the fraction meeting an SLO.
- [ ] Remove the span-derived .NET gauge and Node `wallow.request.duration` gauge. Update `scripts/telemetry-consumer.mjs`, `docker/observability/dashboards/applications.json` and all gauge or minimum-export-count assertions. Provide service-filtered rate, errors and p50/p95/p99. Compare API and BFF separately to avoid counting one user action twice.

**Exit evidence** — Drive each runtime separately with 90 successes, 10 failures and 25 jobs at root sampling 0 and 1 in the test fixture. Compare decoded cumulative point deltas against a warmed baseline. Expect 100 HTTP observations and 10 HTTP failures in every run. Query actual Prometheus, Loki and Tempo for both destinations. Verify trace counts change with sampling while metrics stay stable. Use a tolerance for PromQL rate extrapolation, never for decoded counts.

## 6. Ship a reference journey in Wallow itself

- [ ] Start with `apps/wallow-web/src/features/inquiries/components/CreateInquiryForm.tsx`. Instrument the existing client transport and `apps/wallow-web/src/app/lib/bff.server.ts`. Pass through the original request so the proxy retains peer address and streaming semantics. Add an optional injected outbound transport to `packages/sdk/src/server/bff-server.ts` and `proxy.ts`. Keep the SDK usable with no telemetry package. Preserve login, session refresh, retries, redirects and CSRF behavior.
- [ ] Wire `apps/wallow-auth/src/shared/lib/api-passthrough.server.ts` and each app's log ingest into the same server policy. Keep the existing local browser logger path where no Faro receiver exists. For registered apps use `createBrowserRelay` with the host's validated session and one browser transport. Exclude telemetry routes from instrumentation. Avoid double capture between the legacy logger and Faro.
- [ ] Keep Faro's bounded browser queue and second sanitization at the relay. Enforce 48 KiB per batch, 256 KiB buffered, 8 KiB per event, 32 attributes and 1 KiB ordinary values. Preserve the existing owned-origin and `redirect: "error"` rule. Test default-follow requests without trace headers and controlled first-party requests with correlation. Verify browser 4xx classification, idle export, private source-map lookup and context reset.
- [ ] Follow `SubmitInquiryHandler` through the actual database operation, `InquirySubmittedDomainEventHandler`, `InquirySubmittedEvent` and a Notifications consumer. Try Npgsql tracing first and verify its output before adding any EF Core instrumentation. Evaluate the cache path on a separate hit/miss fixture. Remove duplicate dependency spans and prevent statement text, message payloads and cache keys from entering telemetry.
- [ ] Check Wolverine's existing native sources first. Extend `WolverineModuleTaggingMiddleware.cs` only for missing behavior. Carry W3C context through trusted message metadata and restore it on consumption. Model queued consumers with CONSUMER spans and explicit parents or links. Keep inline work under its active operation. Verify fan-out, retries, dead letters, failure timing and cleanup when no HTTP request is active.

**Exit evidence** — Use a synthetic inquiry and local test delivery sink. Follow a browser CLIENT span through Node SERVER, Node CLIENT, API SERVER, database and notification processing. Assert exact parent or link IDs and navigate from a correlated log to the trace and back. Verify no inquiry content reaches telemetry. Keep the external registration-to-500 proof and a server-only failure as separate cases.

## 7. Make telemetry useful across replicas and during loss

- [ ] In `docker/observability/config.alloy` trial the memory limiter immediately after the receiver. Confirm receiver metadata survives. Apply trusted identity and filtering before any batching or aggregation. Keep the existing shared 64 MiB per-signal queues, two workers, five-second export timeout, 30-second retry budget and 700/850 MiB soft/hard limits until tests justify a change. Monitor the separate native Faro-to-Loki writer. Apply appropriate memory and attribute safeguards to the direct collector in `docker/alloy/config.alloy` as well. Keep registered identity enforcement exclusive to the gateway route.
- [ ] In `prometheus.yml` verify `service.instance.id` becomes `instance` and each process owns its cumulative series. Test two producers with the same service name and version, a restart and deliberately delayed batches. Prefer ordered writes. If real samples still arrive late, choose a measured out-of-order window and record its storage cost. A window cannot fix two writers sharing the same series.
- [ ] Set per-instrument dimension allowlists and cardinality limits using SDK views. Estimate active series from distinct dimension combinations × replicas × histogram series per combination. For 15 finite classic boundaries budget 18 series per combination including +Inf, sum and count. Compare estimates with active TSDB series and Loki stream counts at peak. Track overflows. Never promote user, client IP, session, trace, request or instance IDs to Loki indexes.
- [ ] Review `loki.yml` and the Prometheus promotion list. Avoid redundant application and namespace labels where they are identical. Keep release filtering usable through structured metadata or resource joins if release churn is too costly. Preserve the trusted registration field for diagnosis. Source dashboard choices from independent registration metadata or a tested union across signals. An application with only metrics or browser logs must be discoverable with Wallow stopped.
- [ ] Extend `GatewayHealth.cs`, `TelemetryReconciliationService.cs` and `dashboards/stack-health.json`. Report local producer queue bytes and oldest age, attempted requests, accepted and rejected items, retries, drops by bounded reason, unknown outcomes, gateway refusals, collector queue pressure, Faro failures, provisioning lag and pending revocations. Count spans, records and data points separately. Use process-local stats or private scrapes for producer faults so a failed exporter does not report through itself.
- [ ] Add a low-rate synthetic request with a known log, trace and metric. Query each store through a private read path. Export freshness and time-to-query independently of the producer pipeline. Never put the synthetic trace ID into metric labels. Provide a runbook per actionable condition and optional Grafana rules for sustained drops, stale probes, queue saturation, SLO burn and 80/90% storage thresholds. Keep outbound notifications disabled unless an operator configures recipients.

- [ ] For the initial alert trial use three consecutive missed canary intervals, queue utilization above 80% for five minutes and a nonzero sustained drop rate over five minutes. Pair every rule with a test for missing input and recovery. Tune thresholds from step 8 and document the operator's first action. Surface the age of the oldest outstanding provisioning revision alongside affected counts without listing credentials.

**Exit evidence** — Distinguish application silence, producer loss, refusal, collector backlog, backend failure and missing monitoring during separate fault exercises. Disable a receiver and confirm the independent health signal still changes. Check application overview, investigation, stack health and trace-to-log links against a browser-only, metrics-only and mixed deployment.

## 8. Measure a supported workload and rehearse recovery

Extend `docker/observability/verify-load.py` and `packages/telemetry/scripts/sustained-consumer.mjs`. Use a disposable Compose project and an empty data directory. The [prior exercise](../2026-09-07/1510-observability-investigation-and-operations.md) reached Grafana's 512 MiB limit. Repeat it before increasing traffic. Record peak memory, CPU, queue age, downstream rejections, disk growth, request latency and query latency at each level.

| Exercise | Proposed test | Pass condition |
|---|---|---|
| Normal traffic | Five minutes each at 1, 5, 10 and 50 requests/s. Compare disabled and enabled runs, one and two replicas, with and without browser logs. | Establish the highest repeatable level with no unexplained loss, no sustained backlog, no OOM and unchanged application results. Report the measured overhead. |
| Competition | Two registrations, one bursting beyond its allowance, with control updates and normal traffic on the other. | The quiet registration remains usable, control work completes, and counted refusals explain losses. |
| Outage | Stop Alloy, each backend separately, then Wallow. Inject a slow response and recover. | Operations retain their expected responses, queues stay bounded, new data becomes queryable after recovery and established remote ingestion survives Wallow shutdown. |
| Persistence | Flush to storage, recreate services and restore a disposable copy of the registry and matching storage. | Historical records, registration revisions, revocations, tombstones and rotation deadlines survive. Prove backend reads after flush. Record recovery time and known loss. |
| Capacity | Verify the target mount and actual quota enforcement. Exercise exhaustion only on a disposable volume. | Warning, critical and unknown states are distinguishable. Unsupported quota enforcement stays explicitly unverified. |

- [ ] Repeat the highest passing normal load for at least 30 minutes with dashboard queries and compaction. Report incident-free and overload results separately. Publish a throughput range tied to payload sizes, replica counts, trace policy and hardware. Treat these durations and rates as proposed experiments, never a promised capacity.
- [ ] Compare decoded producer totals, per-hop admissions, downstream drops and stored synthetic events after drain. For cumulative metrics compare measurement deltas instead of summing exported snapshots. Bound shutdown to five seconds. Abrupt process death can leave an unobservable gap. Record that uncertainty.
- [ ] Preserve 14-day logs, 7-day traces and 30-day metrics with the 8 GB Prometheus retained-block limit. Include head, WAL, cache and operational logs in the 60 GB disk plan. Use `storage-readiness.py` and `verify-retention.py` with the documented disposable setup. Separate single-VM restart recovery from disaster recovery.

**Exit evidence** — Attach a sanitized capacity report and recovery runbook. Keep real Debian storage verification under [#253](https://github.com/bc-solutions-coder/wallow/issues/253) and real operator access under [#252](https://github.com/bc-solutions-coder/wallow/issues/252). A successful local proxy or retention simulation does not close those checks.

## 9. Make the default path teachable

- [ ] Start at `README.md` and `docs/getting-started/fork-guide.md`. Link one short quickstart to `docs/operations/observability.md`. Update `docs/getting-started/configuration.md`, `docs/development/logging.md`, `packages/telemetry/README.md`, `docker/observability/README.md` and `docs/toc.yml`. Remove obsolete keys, transport claims and conflicting defaults. Keep implementation plans outside DocFX.
- [ ] Publish two worked examples. For local forks, start infrastructure, configure the direct collector, launch the app, submit a synthetic inquiry and find its service, log, trace and histogram. For registered consumers, enable observability in the UI, copy the one-time block to the server, install the package, initialize once, mount the relay and verify a request. Document the precise ports, environment files, UI navigation and expected output verified by automation.
- [ ] Add an extension recipe maintained as executable examples. In .NET use `Diagnostics.CreateActivitySource("Inquiries")` and `Diagnostics.CreateMeter("Inquiries")`. In Node request the host's tracer and meter through `@opentelemetry/api`. Emit `inquiry.submitted` and increment one `inquiry.submissions` counter with a bounded `outcome` such as `accepted` or `rejected`. Never attach inquiry fields. Show the resulting query with a renamed fork prefix.
- [ ] Publish a versioned signal catalog with owner, meaning, emission point, name, units, allowed dimensions, sampling, privacy, retention and consuming panels. Include a troubleshooting path for a missing signal, empty filters, 401, 413, 429 and unavailable storage. Explain how to use a different OTLP-compatible backend in direct mode.
- [ ] Have the isolated consumer build and run those examples from the packed package with no workspace resolution. Test a renamed service and a custom module with no collector edit. Exercise an existing host SDK, an uninstrumented consumer and disposal. Record exact package versions and migration notes for removed settings. Verify a published package separately under [#254](https://github.com/bc-solutions-coder/wallow/issues/254).

**Exit evidence** — A fresh fork can send and find all three server signals, trace the reference request and add the custom metric by following the guide. Registration remains optional. No CLI, custom gateway route, extra provider or manual collector change is needed for a new app.

## Verification and release

Run focused checks from the repository root as the relevant code lands. Install from the lockfile, build the package graph and install Chromium first. Use the repository's Node 24, pinned pnpm and .NET 11 SDK. Run the Docker-dependent jobs in a disposable environment.

```sh
pnpm install --frozen-lockfile
pnpm --filter ./packages/testing exec playwright install --with-deps chromium
pnpm exec turbo run build typecheck
pnpm --filter @bc-solutions-coder/telemetry test
./scripts/run-tests.sh arch
./scripts/run-tests.sh api
./scripts/run-tests.sh api/tests/Wallow.TelemetryGateway.Tests
./scripts/check-telemetry-artifact.sh
```

Before merging the coordinated change, run the full gates. Keep browser tests serialized.

```sh
pnpm check
pnpm lint:actions
./scripts/run-tests.sh
./scripts/run-tests.sh integration
```

For the real-stack job, follow the [disposable stack setup](../../../docker/observability/README.md) in a separate checkout. For a project named `observability-proof`, run the existing collector boundary and query proofs, then use its private network for both consumers. The sustained run also needs matching project names for container statistics.

```sh
export OBSERVABILITY_PROOF_PROJECT=observability-proof
export OBSERVABILITY_PROOF_NETWORK=observability-proof_storage
./scripts/check-telemetry-consumer.sh
PROOF_STRESS=1 ./scripts/check-browser-telemetry-consumer.sh
```

Extend `.github/workflows/js.yml` and the .NET checks called by `.github/workflows/ci.yml` with receiver, query and packed application tests. Use test credentials generated per run. Run full failure, sustained-load and recovery scenarios in a disposable scheduled or release job. Keep Debian, Pangolin and registry publication evidence separately identified. Record revision, versions, workload, commands, sanitized queries, trace IDs, observed values, loss and any unverified condition. Never include credentials or raw configuration dumps.

## Finding-by-finding sign-off

| Finding | Steps | Required proof |
|---|---|---|
| 1. Node export volume | 1, 4, 5, 8 | 32-POST baseline replaced by batched traffic and measured load results |
| 2. Missing metrics and SLOs | 5, 7 | Correct counts with tracing off and on, module meters and matching histograms |
| 3. Conflicting sampling | 3, 5, 6 | Mode, parent flag and public-edge matrix plus actual outbound headers |
| 4. Partial acceptance and retries | 1, 4 | Both encodings, rejection counts, retry deadlines and no queue wipe |
| 5. Configuration drift | 3, 5, 9 | Every supported launch path sends exactly the intended signals |
| 6. Misleading dashboards | 2, 5, 7 | Default and filtered dashboard tests, correct errors and unknown states |
| 7. Privacy differences | 3, 4, 6 | Clean outbound and stored data, trusted attribution and no stale session data |
| 8. Lost trace and log semantics | 5, 6 | Correct roles, status, scopes, links, typed fields and one canonical error |
| 9. Replica and cardinality risks | 3, 7, 8 | Distinct writers, restart and delayed batch results, measured series budget |
| 10. End-to-end health | 7, 8 | Independent canary, fault diagnosis, capacity and recovery evidence |
| 11. Fork experience | 6, 9 | Real bundled journey and an isolated consumer extending the defaults |

If a cutover fails its gates, keep it unmerged. If a merged change must be backed out, revert the producer, dependent query and configuration changes together. Do not enable dual export as a fallback. Preserve registration data and the control plane.

## Upstream references

- [OpenTelemetry library guidance](https://opentelemetry.io/docs/specs/otel/library-guidelines/), [Node SDK setup](https://opentelemetry.io/docs/languages/js/getting-started/nodejs/), [JS exporters](https://opentelemetry.io/docs/languages/js/exporters/) and [JS propagation](https://opentelemetry.io/docs/languages/js/propagation/).
- [.NET OTLP exporter](https://github.com/open-telemetry/opentelemetry-dotnet/blob/main/src/OpenTelemetry.Exporter.OpenTelemetryProtocol/README.md), [.NET log correlation](https://opentelemetry.io/docs/languages/dotnet/logs/correlation/) and [ASP.NET Core 11 metrics](https://learn.microsoft.com/en-us/aspnet/core/metrics/http?view=aspnetcore-11.0).
- [OTLP responses](https://opentelemetry.io/docs/specs/otlp/), [exporter settings](https://opentelemetry.io/docs/specs/otel/protocol/exporter/), [sampling](https://opentelemetry.io/docs/specs/otel/trace/sdk/) and [sensitive data](https://opentelemetry.io/docs/security/handling-sensitive-data/).
- [Service identity](https://opentelemetry.io/docs/specs/semconv/resource/service/), [HTTP spans](https://opentelemetry.io/docs/specs/semconv/http/http-spans/) and [HTTP metrics](https://opentelemetry.io/docs/specs/semconv/http/http-metrics/).
- [Prometheus OTLP ingestion](https://prometheus.io/docs/guides/opentelemetry/), [histograms](https://prometheus.io/docs/practices/histograms/), [Loki selector constraints](https://grafana.com/docs/loki/latest/release-notes/v2-3/) and [collector scaling](https://opentelemetry.io/docs/collector/scaling/).
