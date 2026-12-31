**status: active**

# Standardize OpenTelemetry across Wallow

A developer should be able to fork Wallow, submit an inquiry, find the request in Grafana, follow it through the API and notification worker, and add a business metric without writing an exporter. An operator should be able to tell a quiet service from a broken telemetry pipeline.

This plan covers the eleven findings from the review of [9d6e807](https://github.com/bc-solutions-coder/wallow/tree/9d6e807f9f221606faf66ca434a0963cfafa5c36). It extends [the observability specification](https://github.com/bc-solutions-coder/wallow/issues/245) and [the accepted end-to-end scenarios](https://github.com/bc-solutions-coder/wallow/issues/240). The checkboxes track evidence. Implementation, publication and operational acceptance are separate.

## Implementation status

The working tree contains changes C01 through C12. Use the [fork walkthrough](../../getting-started/observability.md), [signal catalog](../../development/telemetry-contract.md#signal-catalog-v1), [validation and recovery results](../../operations/observability-validation.md) and [release checklist](../../operations/ci-publication.md#telemetry-release-evidence) for the current procedures. The change map below describes the original scope.

- C11 was checked from a clean source tree without workspace modules. The packed 0.2.0 candidate passed strict declaration and example checks, a renamed module with package-managed providers and a separate official Node SDK host, disabled export, shutdown, and Chromium delivery through the registered relay to a loopback receiver. Decoded protobuf confirmed the same trace and span IDs on the application event and one counter point with the expected outcome. The guide, catalog and navigation render in DocFX.
- C12 extends the existing required jobs. The manual and weekly workflow provisions separate disposable projects and restricts uploaded evidence to selected fields. Local checks cover the workflow policy, CI contracts, rendered selector matrix, packaged entry points and dashboard expressions. A workflow file in a checkout does not establish a successful hosted run.
- Keep release sign-off open until the seeded browser journey, packaged image upgrade and rollback, scheduled load and restore with Grafana, real identity and storage controls and post-publication checks have independent evidence. [Issue 254](https://github.com/bc-solutions-coder/wallow/issues/254) tracks the registry check. No release is implied by the package manifest version.

## Delivery map

**Start with steps 1 and 2.** They establish reproducible tests and fix misleading dashboards immediately. Steps 3 and 4 establish the shared contract. Build both runtime changes in step 5 against those fixtures. Land the HTTP metric change, consumers and dependent dashboard together. Remove each superseded path with the change that migrates its last caller. Keep each merged revision runnable.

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

Draft the examples in step 3 and run them throughout. Step 9 publishes verified instructions. Steps 6 and 7 can proceed independently. Customer access to Grafana and horizontal scaling of the SQLite gateway remain out of scope.

### How to use this plan

The nine steps group the engineering requirements. The twelve change sets below define the recommended **merge order**. Each change set has a proposed owner, prerequisites, a list of files and an acceptance check in the [repository change list](#repository-change-list). The [sign-off table](#finding-by-finding-sign-off) maps the work back to the original review.

**First milestone** — C01 and C02 make the current pipeline measurable and fix existing dashboards. **Second milestone** — C03 through C07 deliver the SDKs and a single Compose command for a fresh fork or an existing collector. **Third milestone** — C08 through C12 prove the full journey, capacity, recovery and release experience. Avoid a single repository-wide merge.

| Change | Deliverable | Requires | Plan steps |
|---|---|---|---|
| [C01](#c01-capture-baseline-and-sdk-evidence) | Capture baseline and SDK evidence | None | 1 |
| [C02](#c02-correct-dashboard-queries) | Correct dashboard queries | C01 | 2 |
| [C03](#c03-define-configuration-and-privacy) | Define configuration and privacy | C01 | 3 |
| [C04](#c04-prove-the-gateway-contract) | Prove the gateway contract | C01, C03 | 4 |
| [C05](#c05-move-both-servers-to-the-sdks) | Move both servers to the SDKs | C02, C03, C04 | 4, 5 |
| [C06](#c06-connect-web-auth-and-browser-telemetry) | Connect web, auth and browser telemetry | C05 | 6 |
| [C07](#c07-ship-the-three-docker-deployment-modes) | Ship the three Docker deployment modes | C05, C06 | 3, 5, 6 |
| [C08](#c08-instrument-the-inquiry-and-worker-journey) | Instrument the inquiry and worker journey | C05, C06 | 6 |
| [C09](#c09-protect-identity-and-measure-pipeline-health) | Protect identity and measure pipeline health | C04, C05 | 7 |
| [C10](#c10-measure-capacity-and-recovery) | Measure capacity and recovery | C07, C08, C09 | 8 |
| [C11](#c11-publish-the-fork-workflow) | Publish the fork workflow | C08, C09, C10 | 9 |
| [C12](#c12-enforce-the-release-checks) | Enforce the release checks | C10, C11 | 9 |

Treat C05 as the coordinated signal change. Prepare the .NET and Node implementations as independently reviewable commits using the same fixtures, then merge with the updated histogram consumers. C06 migrates the two apps before retiring the private logger transport. C07 changes the packaged deployment only when those images support the common protocol. During C05 and C06 verify the protocols explicitly. In particular, remove the legacy Aspire `http/json` value from Node at the same time as the new JS SDK is enabled. The C09 operations work can proceed while C06–C08 are underway. Put the tests for each change in that change itself. C12 makes those tests repeatable in CI.

Keep this upgrade within the observability boundary. No database migrations, OIDC contract changes, new registration permissions, regenerated OpenAPI client, replacement ingress or new MCP server are planned. Existing operator controls and the separate storage deployment stay independent. The bundled image is for evaluation. Prefer an existing central collector for a durable deployment.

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
| Direct | `OTEL_EXPORTER_OTLP_ENDPOINT`, protocol, service name and resource attributes | Send all three server signals by default. Honor explicit signal selection for a logs-only collector. Local recipe uses HTTP/protobuf on 4318. Preserve explicitly configured .NET gRPC on 4317. |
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

### Proposed operator workflow for C07

Choose the stack in `docker/.env.production`, after the normal domain, image tag and secret setup. These keys and commands describe the target release. At the reviewed revision, `WALLOW_OBSERVABILITY=true` only enables the bundled profile. The review used temporary overrides with .NET gRPC and Node HTTP/JSON. The planned files replace those prototypes after both SDK integrations support OTLP/HTTP protobuf.

```dotenv
# Proposed template. Set the mode first and leave the derived lines in place.
OBSERVABILITY_MODE=disabled
COMPOSE_PATH_SEPARATOR=:
COMPOSE_FILE=docker-compose.production.yml:compose.${OBSERVABILITY_MODE}.yml
```

| Set OBSERVABILITY_MODE to | Also configure | Expected services and evidence |
|---|---|---|
| `bundled` | Unique `GF_ADMIN_PASSWORD` from the existing generator | Adds only Alloy and LGTM. Sign in on loopback port 3001 and check the four Wallow dashboards. |
| `centralized` | `OTEL_EXPORTER_OTLP_ENDPOINT=https://collector.example.org:4318` and the operator's required authentication | Same app images, one existing OTLP/HTTP protobuf destination, no bundled containers. Query the remote stores using the operator's existing UI. |
| `disabled` | No remote settings | No OTLP requests, no local stack, application console logging continues. |

After preparing the production environment, run this from the repository root for the Caddy example. Replace `direct` with `pangolin` for the tunnel or omit the edge profile for a host proxy.

```sh
cd docker
docker compose --env-file .env.production --profile direct config --quiet
docker compose --env-file .env.production --profile direct up -d --no-build
```

The selector uses native Compose file merging. An explicit `-f docker-compose.production.yml` alone would bypass it. Keep the existing `./wallow` helper on the same selection by validating the mode against a closed list and passing the exact base and selected override with `-f` after its initial base-only settings read. Preserve its environment isolation. Update every lifecycle command, including backup, status and rollback. Retire the old boolean and profile together. Reject a stale boolean with a migration hint. Map true to bundled and false to disabled when editing the environment.

**Validation already performed** — With temporary configuration and Compose 2.40.3, all nine combinations of the three modes and Caddy, Pangolin or external ingress rendered with the expected services, protocols and endpoints. Unknown mode and missing central endpoint failed for all three ingress choices. This confirms the selection mechanism only. It does not verify a released archive, the full application, live host routing, TLS credentials or a live central switch.

**Credentials and interoperability** — Define one documented runtime contract for server-only headers and CA trust. Use a proposed Wallow input `WALLOW_OTLP_HEADERS_FILE` for a bounded JSON map of header names to string values. Reject invalid names, newlines and conflicting inline headers. Allow only the expected destination to receive them. For private collectors, mount a read-only secret per service and pass its file path to the resolver. Pass validated headers through official exporter options. Exclude secrets from builds, rendered evidence and logs. Test a collector requiring authentication and a wrong credential. For a vendor that only accepts a different protocol, point the three apps at a trusted collector that translates it. Keep remote storage and dashboard management outside Wallow.

**Existing logs-only system** — If it accepts OTLP logs, use the centralized override and its base URL. For this direct mode only, pass `OTEL_LOGS_EXPORTER=otlp`, `OTEL_TRACES_EXPORTER=none` and `OTEL_METRICS_EXPORTER=none` to each server. Default all three to `otlp` in the absence of overrides. Apply these settings explicitly in both host integrations because SDK environment support varies. Test that the receiver sees only `/v1/logs`, each event arrives once in a successful run and disabled signals appear as unconfigured in health checks. If the service cannot ingest OTLP, route through the organization's collector with its supported output or use existing collection of structured console logs with direct export disabled. If traces and metrics are required elsewhere, use one upstream collector with a pipeline for each signal. Avoid exporting the same logs twice.

**Registered apps** — Registration is a separate way to authorize an individual app. A registered consumer uses the one-time gateway block with the same-origin relay. Do not share a bearer across registrations or send the management secret from a producer. A central installation can itself be the independent Wallow project. For server-only OTLP to that gateway, set the central base URL and provision the correct bearer, environment and release headers separately for each service. For a full registered integration including Faro, use the registered host configuration and omit standard exporter settings for that service. Test these paths independently. Keep working registrations operational when the Wallow application is stopped.

**Switch and reverse** — Save a protected copy of the previous environment, override and image tag. Validate the next destination with a synthetic non-sensitive probe before changing live routing. Reapply only the three app services for a same-tag switch when their dependencies are ready. Start the bundled pair first if selected. Verify a fresh marker in the intended stores and no new copy at the old destination after in-flight work drains. Stop the old project-owned Alloy and LGTM services explicitly using their previous file selection. Avoid orphan removal and volume deletion. The helper rejects a same-version update, so document the direct Compose path for a mode-only change. On failure restore the previous settings, reapply and repeat the probe. History stays at its original destination. Treat app recreation as a possible interruption.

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

- [ ] Start with `apps/wallow-web/src/features/inquiries/components/CreateInquiryForm.tsx`. Instrument the existing client transport and `apps/wallow-web/src/app/lib/bff.server.ts`. Pass through the original request so the proxy retains peer address and streaming semantics. Reuse the existing fetch option in the browser SDK. Add an optional outbound transport to `packages/sdk/src/server/bff-server.ts`, `proxy.ts` and `passthrough.ts`. Keep the SDK usable with no telemetry package. Preserve login, session refresh, retries, redirects and CSRF behavior.
- [ ] Wire `apps/wallow-auth/src/shared/lib/api-passthrough.server.ts` and each app's log ingest into the same server policy. Keep the existing local browser logger path where no Faro receiver exists. For registered apps use `createBrowserRelay` with the host's validated session and one browser transport. Exclude telemetry routes from instrumentation. Avoid double capture between the legacy logger and Faro.
- [ ] Keep Faro's bounded browser queue and second sanitization at the relay. Enforce 48 KiB per batch, 256 KiB buffered, 8 KiB per event, 32 attributes and 1 KiB ordinary values. Preserve the existing owned-origin and `redirect: "error"` rule. Test default-follow requests without trace headers and controlled first-party requests with correlation. Verify browser 4xx classification, idle export, private source-map lookup and context reset.
- [ ] Follow `SubmitInquiryHandler` through the actual database operation, `InquirySubmittedDomainEventHandler`, `InquirySubmittedEvent` and a Notifications consumer. Try Npgsql tracing first and verify its output before adding any EF Core instrumentation. Evaluate the cache path on a separate hit/miss fixture. Remove duplicate dependency spans and prevent statement text, message payloads and cache keys from entering telemetry.
- [ ] Check Wolverine's existing native sources first. Extend `WolverineModuleTaggingMiddleware.cs` only for missing behavior. Carry W3C context through trusted message metadata and restore it on consumption. Model queued consumers with CONSUMER spans and explicit parents or links. Keep inline work under its active operation. Verify fan-out, retries, dead letters, failure timing and cleanup when no HTTP request is active.

**Test the real route** — Use `apps/wallow-web/e2e-cross-app/` for the authenticated journey. The backend-free suite cannot exercise this flow. On a web origin that serves the BFF, expect browser → Node → API. In the supplied path-based Caddy configuration, `/api/*` goes directly to the API. For that request expect browser → API and test the Node hop on a route actually served by Node. Preserve session and authorization boundaries. Assert a joined browser trace only when that transport uses the owned-origin no-redirect policy. Default-follow requests require a separate no-header assertion.

**Exit evidence** — In the BFF fixture, use a synthetic inquiry and local test delivery sink. Follow a browser CLIENT span through Node SERVER, Node CLIENT, API SERVER, database and notification processing. Assert exact parent or link IDs and navigate from a correlated log to the trace and back. Verify no inquiry content reaches telemetry. Keep the external registration-to-500 proof and a server-only failure as separate cases.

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

- [x] Start at `README.md` and `docs/getting-started/fork-guide.md`. Link one short quickstart to `docs/operations/observability.md`. Update `docs/getting-started/configuration.md`, `docs/development/logging.md`, `packages/telemetry/README.md`, `docker/observability/README.md` and `docs/toc.yml`. Remove obsolete keys, transport claims and conflicting defaults. Keep implementation plans outside DocFX.
- [ ] Publish two worked examples. For local forks, start infrastructure, configure the direct collector, launch the app, submit a synthetic inquiry and find its service, log, trace and histogram. For registered consumers, enable observability in the UI, copy the one-time block to the server, install the package, initialize once, mount the relay and verify a request. Document the precise ports, environment files, UI navigation and expected output verified by automation.
- [x] Add an extension recipe maintained as executable examples. In .NET use `Diagnostics.CreateActivitySource("Inquiries")` and `Diagnostics.CreateMeter("Inquiries")`. In Node request the host's tracer and meter through `@opentelemetry/api`. Emit `inquiry.submitted` and increment one `inquiry.submissions` counter with a bounded `outcome` such as `accepted` or `rejected`. Never attach inquiry fields. Show the resulting query with a renamed fork prefix.
- [x] Publish a versioned signal catalog with owner, meaning, emission point, name, units, allowed dimensions, sampling, privacy, retention and consuming panels. Include a troubleshooting path for a missing signal, empty filters, 401, 413, 429 and unavailable storage. Explain how to use a different OTLP-compatible backend in direct mode.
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

Before merging the coordinated change, run the full gates. The E2E runner requires a disposable Docker environment. Use a Linux runner for the release archive smoke check. Keep browser tests serialized.

```sh
pnpm check
pnpm lint:actions
./scripts/run-tests.sh
./scripts/run-tests.sh integration
./scripts/e2e.sh
./scripts/ci/deployment-smoke.sh --config-only
```

For the real-stack job, follow the [disposable stack setup](../../../docker/observability/README.md) in a separate checkout. For a project named `observability-proof`, run the existing collector boundary and query proofs, then use its private network for both consumers. The sustained run also needs matching project names for container statistics. Prepare the mounted directories and both the query and ingestion profiles per the operator guide. Running setup alone starts only the query services.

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

## Repository change list

Each path is relative to the repository root. **Edit** means a planned change to an existing file. **Add** names a proposed new file. **Remove** requires the replacement tests and migrated callers to pass. **Regenerate** means use the owning tool. **Test only** identifies regression coverage with no planned edit. **Conditional** identifies work gated by an SDK capability test or operator choice.

Across 12 change sets the inventory covers **218 unique paths**. The proposed baseline is 139 edits, 23 additions, 6 removals and 3 regenerated files. Another 44 paths are verification targets and 3 are conditional. File names for additions may evolve. A path can appear in several change sets. These counts describe the expected scope at the reviewed revision.

| Change | Paths to change | Test only | Conditional | Findings |
|---|---|---|---|---|
| [C01](#c01-capture-baseline-and-sdk-evidence) | 11 | 0 | 0 | 1, 2, 3, 4, 7, 8 |
| [C02](#c02-correct-dashboard-queries) | 5 | 0 | 0 | 6 |
| [C03](#c03-define-configuration-and-privacy) | 13 | 0 | 0 | 3, 5, 7, 9, 11 |
| [C04](#c04-prove-the-gateway-contract) | 7 | 11 | 0 | 1, 4, 7, 10 |
| [C05](#c05-move-both-servers-to-the-sdks) | 36 | 2 | 2 | 1, 2, 3, 4, 5, 7, 8, 9 |
| [C06](#c06-connect-web-auth-and-browser-telemetry) | 41 | 5 | 0 | 3, 5, 7, 8, 11 |
| [C07](#c07-ship-the-three-docker-deployment-modes) | 16 | 5 | 0 | 5, 7, 10, 11 |
| [C08](#c08-instrument-the-inquiry-and-worker-journey) | 10 | 9 | 0 | 2, 7, 8, 9, 11 |
| [C09](#c09-protect-identity-and-measure-pipeline-health) | 14 | 4 | 1 | 2, 6, 7, 9, 10 |
| [C10](#c10-measure-capacity-and-recovery) | 7 | 2 | 0 | 1, 4, 6, 9, 10 |
| [C11](#c11-publish-the-fork-workflow) | 20 | 0 | 0 | 5, 6, 7, 8, 10, 11 |
| [C12](#c12-enforce-the-release-checks) | 6 | 6 | 0 | 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 |

### C01 Capture baseline and SDK evidence

**Suggested owner** — Runtime maintainers

**Acceptance check** — Decode the same fixtures in both runtimes. Publish SDK capability results, byte accounting and the 32-request baseline before selecting an adapter.

| Action | Repository paths | Planned work |
|---|---|---|
| Add | `tests/observability/cases.json` | Share sanitized inputs, expected identities, trusted parent flags, typed values, timing and failure cases. Use fixtures from tests only. |
| Add | `api/tests/Wallow.Api.Tests/OtlpTestReceiver.cs`, `packages/telemetry/src/otlp-receiver.test-support.ts` | Record loopback HTTP requests, decode both OTLP formats and simulate success, partial rejection, throttling, timeouts and cancellations. |
| Edit | `api/Directory.Packages.props`, `pnpm-workspace.yaml` | Pin compatible test decoder versions with the existing central package management and workspace catalog. |
| Regenerate | `pnpm-lock.yaml` | Regenerate with the pinned package manager alongside the receiver test dependencies. |
| Edit | `api/tests/Wallow.Api.Tests/Wallow.Api.Tests.csproj`, `packages/telemetry/package.json` | Add test-only decoder dependencies and wire fixture loading. Keep generated protocol code out of production packages. |
| Edit | `api/tests/Wallow.Api.Tests/IndependentTelemetryTests.cs`, `packages/telemetry/src/server.test.ts` | Capture the current behavior with public API tests. Replace JSON substring and POST-count assumptions as the SDKs land. |
| Edit | `api/tests/Benchmarks/TelemetryPayloadBenchmarks.cs` | Measure batch size, serialization cost and memory at the receiver limit. Compare with the current copy benchmark. |

### C02 Correct dashboard queries

**Suggested owner** — Grafana maintainers

**Acceptance check** — Run rendered panels with no URL filters and known traffic distributions. Verify healthy, idle and missing-data states independently.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `docker/observability/dashboards/applications.json` | Fix All selectors for server and Faro records, preserve multi-value escaping, exercise service and severity filters. |
| Edit | `docker/grafana/dashboards/aspnetcore-otel.json` | Divide error counts by request counts for 4xx, 5xx and combined rates. Keep buckets for quantiles. |
| Edit | `docker/grafana/dashboards/slo-monitoring.json` | Correct availability and burn windows. Define the same scope on both terms. Preserve unknown if there is no denominator. |
| Add | `docker/observability/verify-dashboard-queries.py` | Seed controlled series and exercise real queries and panel time ranges on disposable backends. |
| Edit | `packages/telemetry/scripts/browser-consumer.mjs` | Test the unfiltered page before a selected app. Fail on query errors and wrong values even if HTTP succeeds. |

### C03 Define configuration and privacy

**Suggested owner** — API and package maintainers

**Acceptance check** — Prove mode selection, identity, sampling and privacy with shared cases. Keep new configuration logic under test until the providers consume it.

| Action | Repository paths | Planned work |
|---|---|---|
| Add | `api/src/Wallow.ServiceDefaults/TelemetryOptions.cs` | Resolve the destination, explicit disablement, enabled signals, resource fields, headers, timeouts and sampling once. Keep control-plane settings out. |
| Edit | `api/src/Wallow.ServiceDefaults/TelemetryPrivacy.cs` | Use a field policy with typed values and bounded names. Treat route templates, status and known event IDs separately from free text. |
| Edit | `api/src/Wallow.Api/Logging/PiiDestructuringPolicy.cs` | Align console destructuring with the export policy. Reject sensitive nested properties and unsafe exception text. |
| Edit | `api/src/Wallow.Api/Middleware/TenantBaggageMiddleware.cs` | Stop publishing tenant baggage. Enrich only approved local activity context after validation. |
| Edit | `packages/telemetry/src/configuration.ts` | Resolve explicit options, enabled signals and environment once. Normalize base versus signal URLs. Detect conflicting destinations and validate owned origins. |
| Edit | `packages/telemetry/src/privacy.ts`, `packages/telemetry/src/faro-privacy.ts` | Apply the same bounded policy at producer and relay, including links, nested values, exceptions, stack frames and URLs. |
| Edit | `packages/telemetry/src/limits.ts` | Centralize byte, attribute, queue, age, export and shutdown limits. Remove manual trace-ID constants once unused. |
| Edit | `api/tests/Wallow.Api.Tests/Middleware/TenantBaggageMiddlewareTests.cs` | Exercise local attribution and inspect outbound headers at owned, redirected and external receivers. |
| Add | `api/tests/Wallow.Api.Tests/TelemetryConfigurationTests.cs`, `packages/telemetry/src/configuration.test.ts` | Run the shared launch matrix. Verify invalid configuration names the field without exposing a secret. |
| Edit | `api/tests/Wallow.Architecture.Tests/TraceSamplerConfigurationTests.cs` | Check actual propagation and capture for both modes, trusted decisions and public edges. Avoid relying on formatted sampler descriptions. |
| Add | `docs/development/telemetry-contract.md` | Specify signal names, units, attributes, owner, expected volume, privacy, retention, examples and the queries that consume them. |

### C04 Prove the gateway contract

**Suggested owner** — Gateway maintainers

**Acceptance check** — Round-trip JSON and protobuf responses through the real gateway, including rejection counts, deadlines, tenant isolation and Retry-After.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `api/src/Wallow.TelemetryGateway/GatewayIngress.cs` | Retain the auth-first body limit, bound rewritten Faro bodies, disable redirects, preserve safe OTLP responses and retry guidance, suppress sensitive upstream diagnostics. |
| Test only | `api/src/Wallow.TelemetryGateway/IngestionLimits.cs`, `api/src/Wallow.TelemetryGateway/RegistrationValidation.cs`, `api/src/Wallow.TelemetryGateway/GatewayControl.cs`, `api/src/Wallow.TelemetryGateway/RegistryDb.cs` | Exercise quotas, validation, replay, persistence and tombstones without changing the single-writer registry or credential contract. |
| Test only | `api/src/Wallow.TelemetryGateway/PrivateSourceMaps.cs`, `api/src/Wallow.TelemetryGateway/OperatorBoundary.cs` | Retain authenticated source-map lookup and operator-only query access. |
| Edit | `api/tests/Wallow.TelemetryGateway.Tests/IngestionTests.cs` | Add boundary bytes, forwarded response types, warning-only and nonzero rejections, 429, 503, deadline and redirects. |
| Test only | `api/tests/Wallow.TelemetryGateway.Tests/RegistrationTests.cs`, `api/tests/Wallow.TelemetryGateway.Tests/SourceMapTests.cs`, `api/tests/Wallow.TelemetryGateway.Tests/OperatorBoundaryTests.cs` | Re-run rotation, replay, private maps and operator boundary tests. |
| Edit | `scripts/check-browser-telemetry-consumer.sh`, `scripts/check-telemetry-artifact.sh` | Remove hardcoded JSON assumptions from the proof proxy and recording receiver. Preserve response content type and protocol status. |
| Edit | `docker/observability/verify-gateway-seed.py`, `docker/observability/verify-gateway-query.py`, `docker/observability/verify-collector-boundaries.py` | Verify two registrations, forged metadata, all signals, missing trusted context, collector authentication and post-flush reads. |
| Test only | `api/tests/Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryLifecycleTests.cs`, `api/tests/Modules/Identity/Wallow.Identity.IntegrationTests/OrganizationClients/TelemetryProvisioningTests.cs` | Exercise registration, retries, disablement, previous-secret expiry and pending revocation through existing APIs. |

### C05 Move both servers to the SDKs

**Suggested owner** — API and package maintainers

**Acceptance check** — Land the two producers, dependent assertions and HTTP histogram panels together. Prove 100 HTTP observations, 10 failures and zero job contamination at sampling 0 and 1.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `api/Directory.Packages.props`, `api/src/Wallow.ServiceDefaults/Wallow.ServiceDefaults.csproj`, `api/src/Wallow.Api/Wallow.Api.csproj` | Consolidate official provider and exporter dependencies in ServiceDefaults. Remove unused Serilog OTLP and duplicate instrumentation references after proving coverage. |
| Edit | `pnpm-workspace.yaml`, `packages/telemetry/package.json`, `packages/telemetry/vite.config.ts` | Pin compatible OTel packages. Keep public API identity shared, runtime dependencies publishable, the private logger bundled and Node imports off the browser graph. |
| Regenerate | `pnpm-lock.yaml` | Regenerate with the pinned package manager after manifest changes in C01, C05 and C06. Commit each lockfile change with its manifest. |
| Edit | `api/src/Wallow.ServiceDefaults/Extensions.cs` | Build one resource and sampler. Register ASP.NET Core, Kestrel, runtime, process, HttpClient, cache, module and Wolverine instruments and consistent metric views. |
| Edit | `api/src/Wallow.Api/Program.cs` | Wire one OTel logging path, retain Serilog bootstrap and console output, remove endpoint branches and isolate exporter HTTP traffic. Preserve shutdown order. |
| Edit | `api/src/Wallow.Api/Middleware/GlobalExceptionHandler.cs`, `api/src/Wallow.Api/Logging/ModuleEnricher.cs` | Map handled failures, event IDs and module names consistently. Avoid duplicate canonical errors and raw request paths. |
| Edit | `api/src/Wallow.Api/appsettings.json`, `api/src/Wallow.Api/appsettings.Development.json`, `api/src/Wallow.Api/appsettings.Production.json`, `api/src/Wallow.Api/appsettings.Staging.json`, `api/src/Wallow.Api/appsettings.Testing.json` | Remove stale endpoint and logging switches. Preserve the root sampling setting and safe defaults. Disable accidental network export in tests. |
| Edit | `api/src/Wallow.AppHost/Program.cs` | Verify the API endpoint and identity using Aspire. Keep the existing Aspire settings for the two apps until their SDK integration in C06. Document the Aspire UI boundary. |
| Remove | `api/src/Wallow.ServiceDefaults/IndependentTelemetry.cs`, `api/src/Wallow.ServiceDefaults/IndependentTraceExporter.cs`, `api/src/Wallow.ServiceDefaults/OtlpBatchContent.cs`, `api/src/Wallow.Api/Logging/IndependentTelemetrySink.cs` | Delete the custom serializer, queue, span-derived gauge and independent sink after all call sites, tests and bounded delivery guarantees move. |
| Conditional | `api/src/Wallow.ServiceDefaults/BoundedOtlpExport.cs` | Only if the official exporter fails C01. Implement the missing byte admission or acknowledgement behavior using supported SDK boundaries. |
| Test only | `api/src/Wallow.Api/HealthChecks/HealthCheckMetricsPublisher.cs` | Confirm a health data point reaches both destinations with its check name. |
| Edit | `packages/telemetry/src/server.ts` | Keep the public handler, trace, fetch, logging, flush and shutdown API. Use SDK scope, async context, typed status, one HTTP histogram and batched logs and spans. |
| Edit | `packages/telemetry/src/propagation.ts` | Use the official propagator, a CLIENT span per owned attempt, redirect revalidation and streaming body safeguards. Preserve exact-origin restrictions. |
| Edit | `packages/telemetry/src/exporter.ts` | Replace the per-item JSON POST loop with official exporter and reader setup. Expose bounded, signal-specific delivery diagnostics. |
| Edit | `packages/telemetry/src/crash.ts` | Keep only the fatal-exit fallback that SDK shutdown cannot cover. Bound it and preserve exit status and uncertainty after a partial response. |
| Conditional | `packages/telemetry/src/bounded-export.ts` | Add only the unsupported transport behavior established by the SDK trial. Do not stack queue or retry owners. |
| Edit | `docker/observability/dashboards/applications.json`, `scripts/telemetry-consumer.mjs` | Switch the last gauge consumers to translated HTTP count and bucket series. Test actual results per service instead of minimum export calls. |
| Edit | `docker/grafana/dashboards/module-overview.json`, `docker/grafana/dashboards/dotnet-runtime.json` | Reconcile the module grouping, route templates, runtime instrument names and filters with emitted labels, including a renamed fork. |
| Edit | `api/tools/Wallow.ObservabilityProof/RegistrationProof.cs` | Configure the API as its own registered server and verify correlated HTTP and background work through the real host. |
| Edit | `api/tests/Wallow.Api.Tests/IndependentTelemetryTests.cs`, `packages/telemetry/src/server.test.ts` | Assert SDK payload semantics, bounded admission, deadlines, retry classification, crash deduplication, concurrency and shutdown after removing old exporters. |
| Edit | `api/tests/Wallow.Architecture.Tests/CustomInstrumentExportTests.cs`, `api/tests/Wallow.Architecture.Tests/ServiceDefaultsTests.cs`, `api/tests/Wallow.AppHost.Tests/AppHostEnvironmentWiringTests.cs` | Verify both export destinations, prefix changes, built-in sources and Aspire wiring. |
| Edit | `api/tests/Wallow.Api.Tests/Middleware/GlobalExceptionHandlerTests.cs` | Verify stable events, sanitized fields and one unexpected error. Check handled 400s separately. |
| Test only | `.github/ci/security-exceptions.json` | Recheck the existing deterministic trace fixture exception. Retire it if its fixture disappears. Do not broaden the exception. |

### C06 Connect web, auth and browser telemetry

**Suggested owner** — Frontend and SDK maintainers

**Acceptance check** — Verify browser and Node correlation, SSR separation, worker shutdown, sign-in, redirects, login and logout attribution. The SDK must still work without telemetry installed.

| Action | Repository paths | Planned work |
|---|---|---|
| Test only | `packages/sdk/src/create-sdk.ts`, `packages/sdk/src/create-sdk.test.ts` | Reuse the existing fetch option for browser and SSR clients. Test the caller-supplied transport and request identity. |
| Edit | `packages/sdk/src/server/bff-server.ts`, `packages/sdk/src/server/proxy.ts`, `packages/sdk/src/server/passthrough.ts` | Expose an optional outbound transport on both server presets. Scope it to owned attempts and retain cookies, CSRF, peer address and retry behavior. |
| Edit | `packages/sdk/src/server/bff-server.test.ts`, `packages/sdk/src/server/proxy.test.ts`, `packages/sdk/src/server/passthrough.test.ts` | Cover default fetch, custom fetch, multi-hop redirects, cancellation and refresh. Verify no dependency on an SDK provider. |
| Edit | `packages/telemetry/src/browser.ts`, `packages/telemetry/src/browser-queue.ts` | Preserve Faro performance and same-origin delivery, bound the queue and count refusals. Give HTTP clients correct status and prevent recursive capture. |
| Edit | `packages/telemetry/src/relay.ts` | Stamp only validated session context, enforce payload limits and reject stale context. Do not forward browser-supplied identity or credentials. |
| Edit | `packages/telemetry/src/browser.test.tsx`, `packages/telemetry/src/relay.test.ts` | Run real browser tests for anonymous context, account changes, logout, context reset, redirect safety, failure status and idle traffic. |
| Test only | `packages/telemetry/src/index.ts` | Prove the browser root remains free of Node dependencies, server keys and import-time capture. |
| Regenerate | `pnpm-lock.yaml` | Regenerate with the pinned package manager after wiring the two application manifests. |
| Edit | `api/src/Wallow.AppHost/Program.cs`, `api/tests/Wallow.AppHost.Tests/AppHostEnvironmentWiringTests.cs` | Switch both JS hosts to explicitly named HTTP/protobuf targets with the SDK change. Verify the effective service model. |
| Edit | `apps/wallow-web/package.json`, `apps/wallow-auth/package.json` | Declare the telemetry package at each host. Keep all server configuration runtime-only. |
| Add | `apps/wallow-web/src/app/lib/telemetry.server.ts`, `apps/wallow-auth/src/shared/lib/telemetry.server.ts` | Create per-process providers once and install graceful teardown. Resolve the owned API origin without exposing server settings in hydration. |
| Edit | `apps/wallow-web/src/app/start.ts`, `apps/wallow-auth/src/app/start.ts` | Wrap incoming server work once. Keep request-specific state separate and Node imports behind the server boundary. |
| Edit | `apps/wallow-web/src/app/routes/__root.tsx`, `apps/wallow-auth/src/app/routes/__root.tsx` | Expose nonsecret feature state and relay path only. Initialize the browser once and reset or dispose on session changes. |
| Edit | `apps/wallow-web/src/app/router.tsx`, `apps/wallow-auth/src/app/router.tsx` | Pass the browser transport to createWallowSdk selectively. Keep redirect-dependent navigation functioning. |
| Edit | `apps/wallow-web/src/app/lib/bff.server.ts`, `apps/wallow-auth/src/shared/lib/api-passthrough.server.ts` | Inject the owned outbound transport. Keep the original srvx PeerRequest, base path, trusted proxy resolution and session store. |
| Edit | `apps/wallow-web/src/app/lib/bff.server.test.ts`, `apps/wallow-auth/src/shared/lib/api-passthrough.server.test.ts` | Verify telemetry does not change headers, IP resolution, method, status, cookies or streamed responses. |
| Edit | `apps/wallow-web/src/app/lib/log.server.ts`, `apps/wallow-web/src/app/lib/log-ingest.server.ts`, `apps/wallow-auth/src/shared/lib/log-ingest.server.ts` | Send safe events through the host logger bridge and remove the ad hoc endpoint reads. Keep log rejection and rate limiting intact. |
| Edit | `apps/wallow-web/src/shared/lib/log.ts`, `apps/wallow-auth/src/shared/lib/log.ts` | Select one browser logger per app. Keep existing same-origin log routes when Faro is unavailable. |
| Add | `apps/wallow-web/src/app/routes/bff/telemetry.ts`, `apps/wallow-auth/src/app/routes/telemetry.ts` | Mount the registered Faro relay only when configured. Web resolves the server session and auth supports anonymous diagnostics. Disable recursive self-reporting. |
| Regenerate | `apps/wallow-web/src/app/routeTree.gen.ts`, `apps/wallow-auth/src/app/routeTree.gen.ts` | Regenerate TanStack route trees using the build. Verify a clean second generation. |
| Test only | `apps/wallow-web/Dockerfile`, `apps/wallow-auth/Dockerfile` | Test the built Nitro images, both auth base paths and a server without destination settings. Keep secrets out of builds. |
| Edit | `packages/logger/src/server.ts`, `packages/logger/src/server.test.ts` | Keep the maintained event schema, validation, explicit sink and local logging. Move the safe server record type here. Remove the endpoint option and OTLP re-exports after migrating all callers. |
| Remove | `packages/logger/src/otlp.ts`, `packages/logger/src/otlp.test.ts` | Retire the private handwritten log encoder and its old wire assertions once the SDK bridge and isolated consumer checks cover its callers. |

### C07 Ship the three Docker deployment modes

**Suggested owner** — Deployment maintainers

**Acceptance check** — Run fresh bundled, authenticated centralized and disabled installs from the actual release archive. Change modes at the same image tag without sending to two destinations.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `wallow` | Replace the boolean and fixed Compose selection across check, install, status, logs, backup, update and rollback. Validate allowed modes. Document a mode-only Compose apply without a release update. |
| Edit | `docker/docker-compose.production.yml` | Keep common app images, networks, persistence and independent edge profiles. Remove unconditional Alloy targets and move local observability services out. |
| Add | `docker/compose.bundled.yml` | Add private Alloy and LGTM services, loopback Grafana, required password, dashboard mounts, local targets, internal proxy exclusions and functional readiness probes. |
| Add | `docker/compose.centralized.yml` | Supply one external OTLP base URL and protocol, signal selections, distinct service names and scoped credential file references to the three server processes. Start no local stores. |
| Add | `docker/compose.disabled.yml` | Provide the explicit off selection. Disable exporters and timers at the hosts. Keep console output without a collector dependency. |
| Edit | `docker/.env.production.example`, `scripts/prod-secrets.sh` | Define the three-value selector and derived Compose file list, document TLS and secrets, generate a unique local admin secret, and print the correct startup command. |
| Edit | `docker/docker-compose.yml`, `docker/.env.example`, `docker/alloy/config.alloy` | Align development service names, proxy exclusions, readiness, anonymous access, resource controls and safe filtering. Keep development infrastructure-only. |
| Edit | `docker/grafana/provisioning/dashboards/dashboards.yml` | Use the same provider and mounted dashboard directory in bundled development and evaluation. Avoid duplicate provisioning. |
| Edit | `scripts/check-env.sh`, `scripts/deployment-bundle.sh` | Check every overlay against its template and include the explicit files, provider and dashboards in the release allowlist. Never package secrets. |
| Edit | `scripts/ci/deployment-smoke.sh` | Test selector resolution from an extracted archive, both built-in edges, host ingress, no-export behavior, mode changes and rollback including the selected overlay. |
| Add | `scripts/ci/observability-compose.sh` | Start isolated stacks, exercise the real apps, verify logs-only and three-signal delivery, query the selected destination and check that the old one stops receiving data. Use synthetic credentials and scoped cleanup. |
| Edit | `docker/CLAUDE.md` | Keep deployment instructions and environment checker pairings aligned with the new commands. |
| Test only | `docker/caddy/Caddyfile.production`, `docker/caddy/Caddyfile.example` | Verify the actual API and BFF routes for each topology. Do not change request routing to make a trace look complete. |
| Test only | `docker/docker-compose.test.yml`, `docker/docker-compose.test.proxy.yml`, `scripts/e2e.sh` | Ensure E2E stacks stay isolated and do not inherit the production file list, project name, secrets or telemetry traffic. |

### C08 Instrument the inquiry and worker journey

**Suggested owner** — Backend module maintainers

**Acceptance check** — Submit a permitted synthetic inquiry, follow the trace through SQL and independent notification handlers, then force a retry and dead letter without duplicate failure counts.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Middleware/WolverineModuleTaggingMiddleware.cs` | Scope correlation to each delivery. Preserve parent context or links and count successful and failed attempts exactly once. Respect handler isolation. |
| Test only | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Messaging/WolverineErrorHandlingExtensions.cs` | Exercise existing retry and final error-queue behavior with no policy change. |
| Edit | `api/src/Shared/Wallow.Shared.Infrastructure.Core/Cache/InstrumentedDistributedCache.cs` | Replace arbitrary key prefixes and raw-key fallback with a finite category set and an other bucket. Keep hit and miss counters. |
| Test only | `api/src/Shared/Wallow.Shared.Kernel/Diagnostics.cs`, `api/src/Modules/Identity/Wallow.Identity.Application/Telemetry/IdentityModuleTelemetry.cs` | Reuse existing meter and activity factories and prove module export after rebranding. |
| Add | `api/src/Modules/Inquiries/Wallow.Inquiries.Application/Telemetry/InquiryTelemetry.cs` | Define the extension example with a stable activity source, a submission counter and a finite outcome dimension. |
| Edit | `api/src/Modules/Inquiries/Wallow.Inquiries.Api/Controllers/InquiriesController.cs` | Record one terminal outcome for the authorized submit operation. Use a named LoggerMessage event without submitted fields. Define how pre-action rejects are counted separately. |
| Test only | `api/src/Modules/Inquiries/Wallow.Inquiries.Application/Commands/SubmitInquiry/SubmitInquiryHandler.cs`, `api/src/Modules/Inquiries/Wallow.Inquiries.Application/EventHandlers/InquirySubmittedDomainEventHandler.cs`, `api/src/Modules/Notifications/Wallow.Notifications.Application/EventHandlers/InquirySubmittedNotificationHandler.cs` | Observe the existing save, publish and delivery call chain through framework instrumentation. Keep message payloads and domain logic unchanged. |
| Edit | `api/src/Wallow.Api/Program.cs` | Enable the selected database source and Wolverine instrumentation once after verifying Npgsql output and redaction. Exercise cache hit and miss separately. |
| Edit | `api/tests/Wallow.Shared.Infrastructure.Tests/Middleware/WolverineModuleTaggingMiddlewareTests.cs`, `api/tests/Wallow.Shared.Infrastructure.Tests/Middleware/WolverineModuleTaggingMiddlewareAdditionalTests.cs`, `api/tests/Wallow.Api.Tests/Integration/DeadLetterObservabilityTests.cs` | Check inline versus queued work, worker-only errors, fan-out, retries, cleanup and expected parent links. |
| Edit | `api/tests/Wallow.Shared.Infrastructure.Tests/Cache/InstrumentedDistributedCacheTests.cs` | Send many distinct keys, including keys without separators. Verify bounded categories and no raw key leakage. |
| Test only | `apps/wallow-web/src/features/inquiries/components/CreateInquiryForm.tsx` | Drive the existing form through the SDK. Keep instrumentation outside the UI component. |
| Test only | `apps/wallow-web/e2e-cross-app/login-journey.spec.ts`, `apps/wallow-web/e2e-cross-app/registration.spec.ts` | Preserve the existing login and registration journeys, including the unchecked telemetry path. |
| Add | `apps/wallow-web/e2e-cross-app/inquiry-observability.spec.ts` | Trace a request to the API, storage and worker using a test delivery sink. Check the BFF span only on routes served by Node. Assert correlation, counts and redaction. |

### C09 Protect identity and measure pipeline health

**Suggested owner** — Platform operators

**Acceptance check** — Demonstrate distinct replica series, bounded label growth and end-to-end freshness independent of the app. Exercise each loss point, including the separate Faro writer.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `docker/observability/config.alloy` | Check memory early, retain trusted metadata through identity and privacy transforms, then batch. Verify queues, refusal and writer telemetry for each path. |
| Edit | `docker/observability/prometheus.yml`, `docker/observability/loki.yml` | Verify instance translation and ordering. Review promoted dimensions against measured cardinality, keep release filtering and avoid sensitive indexes. |
| Test only | `docker/observability/tempo.yml` | Verify trace retention, query and storage after block flush. Keep the configured retention unless measurements justify a change. |
| Edit | `docker/observability/datasources.yml`, `docker/observability/dashboards/applications.json` | Test both directions of log and trace navigation. Include metrics-only and Faro-only identities in selectors when Wallow is down. |
| Add | `docker/observability/dashboards/overview.json` | Add a deployment overview with throughput, failures, latency, signal freshness and links to the investigation dashboard. |
| Edit | `docker/observability/dashboards/stack-health.json` | Separate missing data, capacity, refusal, retry, drop and freshness by signal. Include gateway, provisioning and native Faro health where observable. |
| Add | `docker/observability/verify-freshness.py` | Add a private synthetic write-and-query probe and export last successful observations. Do not label metrics with unique test IDs. |
| Edit | `docker/observability/compose.yml`, `docker/observability/setup.py` | Provision the bounded private probe and health collection without depending on the application project. Keep private listeners and generated config protected. |
| Conditional | `docker/observability/alerting/rules.yml` | If optional alerts are enabled, provision tested Grafana rules using measured thresholds and explicit unknown states. Require opt-in for notifications. |
| Edit | `api/src/Wallow.TelemetryGateway/GatewayHealth.cs`, `api/src/Wallow.TelemetryGateway/GatewayIngress.cs`, `api/tests/Wallow.TelemetryGateway.Tests/GatewayHealthTests.cs` | Count requests, refusals, downstream outcomes and latency by bounded status and signal. Keep declared bytes separate from actual accepted data. |
| Edit | `api/src/Modules/Identity/Wallow.Identity.Infrastructure/Services/TelemetryReconciliationService.cs` | Measure oldest pending revision and revocation backlog in the Identity boundary. When Wallow is unavailable display unknown, never healthy. |
| Test only | `api/src/Modules/Identity/Wallow.Identity.Infrastructure/Services/TelemetryProvisioner.cs`, `apps/wallow-web/src/features/organizations/components/ClientObservability.tsx`, `apps/wallow-web/src/features/organizations/components/telemetry-config.ts` | Verify one-time configuration and acknowledgement states remain correct. Do not expose new credentials in the browser. |

### C10 Measure capacity and recovery

**Suggested owner** — Operations

**Acceptance check** — Compare disabled and enabled overhead. Test outages, noisy neighbors, service recreation and disposable quota exhaustion. Report limits, uncertainty and recovery times.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `docker/observability/verify-load.py` | Drive multiple registrations and concurrent control operations with both OTLP formats. Record high-water memory, throughput, latency and drop reasons. |
| Edit | `docker/observability/verify.py`, `docker/observability/verify-retention.py`, `docker/observability/storage-readiness.py` | Capture per-store retention and quota evidence, persistence after flush, unknown enforcement and restore time. Never fill a live data disk. |
| Test only | `docker/observability/verify-operator.py`, `docker/observability/compose.operator.yml` | Repeat local access checks and keep deployed SSO, real peer mappings and Debian validation separate. |
| Edit | `packages/telemetry/scripts/sustained-consumer.mjs`, `scripts/browser-telemetry-consumer.mjs` | Parameterize rate, duration and replicas. Record success and failure workloads, compaction, concurrent queries, peak usage and produced versus recovered data. |
| Add | `scripts/ci/observability-recovery.sh` | Use a uniquely named disposable project. Exercise downstream failures, Wallow teardown, persisted rotation deadlines and recovery with a time limit. |

### C11 Publish the fork workflow

**Suggested owner** — Documentation and package maintainers

**Acceptance check** — Run the examples from a fresh checkout and an isolated package, including a renamed service, a custom metric and a second backend.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `README.md`, `docs/getting-started/fork-guide.md`, `docs/getting-started/onboarding.md`, `docs/getting-started/developer-guide.md` | Lead with one working local setup and the existing-system alternative. Link the reference flow and update Grafana access instructions. |
| Edit | `docs/getting-started/configuration.md`, `docs/operations/deployment.md`, `docs/operations/reverse-proxy.md` | Document mode selection, retired settings, credentials, actual routing, same-tag switches, verification and rollback from a release archive. |
| Edit | `docs/operations/observability.md`, `docs/operations/request-correlation.md`, `docs/development/logging.md` | Publish the signal contract, lookup queries, diagnosis for absent data, event naming, privacy and per-hop correlation. |
| Edit | `docker/observability/README.md`, `docs/operations/ci-publication.md` | Separate operator and consumer procedures. Include measured capacity, alert runbooks, restoration, SSO and the independent project's provisioning steps. |
| Edit | `packages/logger/README.md` | Replace direct exporter instructions with the supported host sink and console examples. |
| Edit | `packages/telemetry/README.md`, `api/README.md`, `api/src/Wallow.Api/README.md`, `apps/wallow-web/README.md`, `apps/wallow-auth/README.md` | Update runtime examples, owned origins, direct versus registered setup, public API changes and the verified extension recipe. |
| Edit | `docs/toc.yml` | Expose the signal catalog and quickstart in DocFX. Keep planning documents outside the published site. |
| Add | `packages/telemetry/scripts/fork-example.mjs` | Exercise the documented Node extension from a packed install with an existing host SDK and with package-owned providers in isolated processes. |

### C12 Enforce the release checks

**Suggested owner** — CI and release maintainers

**Acceptance check** — Verify the packaged deployment, clean fork, browser package, server package, regression tests and evidence checklist. Record publication and live verification separately.

| Action | Repository paths | Planned work |
|---|---|---|
| Edit | `.github/workflows/ci.yml`, `.github/workflows/js.yml` | Add the focused contract, package, dashboard and rendered deployment checks to existing required jobs. Preserve serialized browser tests and CI routing. |
| Add | `.github/workflows/observability.yml` | Run the disposable load and recovery proofs on a schedule or manual trigger. Upload only sanitized summaries. Keep forks usable without external credentials. |
| Edit | `scripts/check-telemetry-artifact.sh`, `scripts/check-telemetry-consumer.sh`, `scripts/check-browser-telemetry-consumer.sh` | Install the produced tarball with no workspace fallback, run the guide example and registration journey. Accept an exact version for a separate post-publication test. |
| Test only | `scripts/ci/pack.sh`, `scripts/check-exports.sh`, `.github/ci/publication.json`, `.github/workflows/release-publish.yml` | Reuse current package names, export checks, independent telemetry versioning and release controls. Check real registry availability only after publication. |
| Test only | `scripts/ci/validation.py`, `scripts/ci/test_validation.py` | Keep required job aggregation correct. Update both only if adding a new required job instead of steps in existing jobs. |

## Upstream references

- [OpenTelemetry library guidance](https://opentelemetry.io/docs/specs/otel/library-guidelines/), [Node SDK setup](https://opentelemetry.io/docs/languages/js/getting-started/nodejs/), [JS exporters](https://opentelemetry.io/docs/languages/js/exporters/) and [JS propagation](https://opentelemetry.io/docs/languages/js/propagation/).
- [.NET OTLP exporter](https://github.com/open-telemetry/opentelemetry-dotnet/blob/main/src/OpenTelemetry.Exporter.OpenTelemetryProtocol/README.md), [.NET log correlation](https://opentelemetry.io/docs/languages/dotnet/logs/correlation/) and [ASP.NET Core 11 metrics](https://learn.microsoft.com/en-us/aspnet/core/metrics/http?view=aspnetcore-11.0).
- [OTLP responses](https://opentelemetry.io/docs/specs/otlp/), [exporter settings](https://opentelemetry.io/docs/specs/otel/protocol/exporter/), [sampling](https://opentelemetry.io/docs/specs/otel/trace/sdk/) and [sensitive data](https://opentelemetry.io/docs/security/handling-sensitive-data/).
- [Service identity](https://opentelemetry.io/docs/specs/semconv/resource/service/), [HTTP spans](https://opentelemetry.io/docs/specs/semconv/http/http-spans/) and [HTTP metrics](https://opentelemetry.io/docs/specs/semconv/http/http-metrics/).
- [Prometheus OTLP ingestion](https://prometheus.io/docs/guides/opentelemetry/), [histograms](https://prometheus.io/docs/practices/histograms/), [Loki selector constraints](https://grafana.com/docs/loki/latest/release-notes/v2-3/) and [collector scaling](https://opentelemetry.io/docs/collector/scaling/).
