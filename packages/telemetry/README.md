# Wallow telemetry

Initialize the server entry once in a Node 24 host after loading configuration.
The browser entry bundles Faro. Neither entry starts providers, registers crash hooks
or contacts a collector on import.

```ts
import { initializeTelemetry } from "@bc-solutions-coder/telemetry/server";

const telemetry = initializeTelemetry({
  serviceName: "shop-web",
  ownedOrigins: ["https://api.example.com"],
});

export const handle = telemetry.instrument(
  async (request) => {
    telemetry.logger.info("work.started", { attempt: 1 });
    const response = await telemetry.fetch("https://api.example.com/work");
    return response;
  },
  { route: "/work" },
);

// During the host's graceful shutdown:
await telemetry.shutdown();
```

## Choose one server destination

| Mode       | Server configuration                                                                                                                                                                                                                                                       |
| ---------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Disabled   | Omit both destinations or set `OTEL_SDK_DISABLED=true`. This explicit switch wins. The event logger writes safe JSON to stdout.                                                                                                                                            |
| Direct     | Set `OTEL_EXPORTER_OTLP_ENDPOINT=https://collector.example:4318` to a collector base address. The integration adds `/v1/logs`, `/v1/traces` and `/v1/metrics` once.                                                                                                        |
| Registered | Supply all four server values `WALLOW_TELEMETRY_ENDPOINT`, `WALLOW_TELEMETRY_CREDENTIAL`, `WALLOW_TELEMETRY_ENVIRONMENT` and `WALLOW_TELEMETRY_RELEASE`. The gateway authenticates all signals and stamps application identity. Only this mode supports the browser relay. |

Use HTTPS. Loopback HTTP works for local testing. Set `WALLOW_OTLP_ALLOW_HTTP=true`
only for an explicitly isolated network such as a private Compose bridge.
Use `NODE_EXTRA_CA_CERTS` at process startup for a custom CA. Credentials belong on
the server. Exporters reject redirects. The only supported protocol is
`OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`. Explicit registered options
`endpoint`, `credential`, `environment` and `release` override their environment
equivalents. For legacy callers passing an endpoint explicitly, environment and release
default to `production` and `unknown`. A registered environment must be `development`,
`test`, `staging` or `production` and enabled for that registration.

Direct mode defaults to `otlp` for each signal. For a logs-only destination, set
`OTEL_TRACES_EXPORTER=none` and `OTEL_METRICS_EXPORTER=none`. Signal-specific endpoints
must match the derived URLs. Mount `WALLOW_OTLP_HEADERS_FILE` as a read-only JSON map
of at most 16 KiB, for example `{"Authorization":"Bearer example"}`. Standard inline
OTLP headers are an alternative for development. Never combine a header file with
inline headers or mix direct and registered destinations.

Set `OTEL_SERVICE_NAME` to override the host fallback. Use `OTEL_RESOURCE_ATTRIBUTES`
for `service.namespace`, `service.version` and `deployment.environment.name`. A process
instance gets an opaque UUID. Automatic machine and user resource detectors are disabled.
Configure root sampling with `OTEL_TRACES_SAMPLER_ARG` from 0 through 1. The package
defaults to 1. If specified, `OTEL_TRACES_SAMPLER` must be `parentbased_traceidratio`.
The deployment can choose a lower direct-production rate.

`checkTelemetryConfig(options)` validates settings and returns a summary without
credentials or URLs. In CI, assert its mode and enabled signals. `strict: true` rejects
startup on configuration errors. By default invalid configuration produces a safe
warning and disables export. No network round trip is required at initialization.
Repeated initialization with identical settings returns the active handle. Shut it down
before reconfiguring.

## Instrument a handler

Use `instrument(handler, { route })` with a matched template. Omit the template when
unmatched. Incoming context is ignored by default. Use `parent: "trusted"` only at
a trusted ingress to continue both sampled and unsampled decisions. A designated
first-party browser route can set `parent: "browser"` after origin validation. This
keeps the correlation IDs and draws a local sampling decision independently of those IDs.
`createTelemetryHost` applies that policy to same-origin POSTs to `/api/v1/inquiries`.
It also exposes a browser log `sink`, a registered-only `relay`, and `run` for server
middleware that needs to preserve the original request and framework response.

The SDK records one SERVER span and one cumulative `http.server.request.duration`
histogram observation in seconds per handled request, independently of trace sampling.
A 4xx server response keeps Unset status. A 5xx or unexpected exception marks an error.
`trace(name, operation)` creates an INTERNAL span and contributes no HTTP observation.
`telemetry.fetch` creates a CLIENT span for each hop and marks 4xx and 5xx as errors.
It strips baggage and incoming trace headers, then injects W3C trace context only
for configured exact origins. Streaming request bodies can be sent once. Redirects
that require replay accept explicit string, URLSearchParams or Blob bodies.
Global fetch stays untouched. Avoid instrumenting the same calls twice with automatic
HTTP or Undici instrumentation.

Use stable event keys and typed counts with `logger.debug`, `info`, `warn`, `error`
and `child`. The private Wallow logger feeds the SDK log processor. Nested and
free-form data are discarded. The export filter bounds technical attributes and keeps
only safe exception classes and file locations. Keep personal information out of event
keys, operation names, route templates and instrumentation scope names.
`captureException(error, true)` records an expected failure as a warning. A repeated
capture of the same error object is suppressed. Node's fatal monitor makes a final
synchronous attempt through a time-limited child process if no full acknowledgement was
received. An uncertain acknowledgement can still cause duplicates.

## Delivery and extension points

Use `@opentelemetry/api` for additional spans and metric instruments after initialization.
Wallow installs a context manager, tracer and meter only where the corresponding SDK
signal is enabled. The shared API remains external in the packed package. The resource,
sampler, processors and reader are configured in `src/runtime.ts`. The metric view in
`src/exporter.ts` limits cardinality to 256 per stream and selects approved dimensions.
Extend the allowlist in `src/privacy.ts` alongside decoded-wire tests.

The SDK owns batching and periodic collection. In the pinned 0.303.0 OTLP exporters,
the default-size trial in `src/otlp-sdk.test.ts` exceeded the 1 MiB gateway limit and
the export callback did not expose rejected-record counts. The adapter uses the SDK's
protobuf serializers and response decoders. It adds encoded-size admission, splitting
on record or complete point boundaries, a single retry policy and acknowledgement
tracking. Remove the adapter when the official exporters can enforce the shared
budget and expose these outcomes. Rerun the trials on upgrades.

The three signals share an 8 MiB encoded budget covering reserved queue data and
in-flight requests. The periodic interval is staggered below five seconds. Each request
and the entire graceful shutdown have separate five-second deadlines. Retryable
responses honor Retry-After. Partial success, redirects, invalid acknowledgements and
ambiguous disconnects never replay. Call `flush()` when needed and `shutdown()` from
the host's close hook. Abrupt termination may lose records.

`stats()` reports reserved bytes, oldest age and per-signal counts. `attempted` counts
requests. `accepted`, `rejected`, `unknown` and `dropped` count spans, log records
or metric points. A positive acknowledgement confirms receiver acceptance only.
`scripts/check-telemetry-artifact.sh` checks a packed install, declarations, a real
protobuf receiver and fatal exit behavior.

From the repository, `pnpm check:telemetry-consumer` builds and packs this package, installs
it outside the workspace, typechecks with NodeNext resolution, then runs a Node 24 container
against the independent observability proof network. It provisions a disposable registration
through the private control API and queries Loki, Tempo and Prometheus, including a fatal
child process. It needs the local stack and generated management credential described in
`docker/observability/README.md`; this proof command is not a product provisioning workflow.

## Browser and same-origin server relay

Mount the registered server relay at a same-origin route. For a trusted reverse proxy,
supply `resolveOrigin(request)` using the same validated origin policy as the host. Pass the validated server session returned
by your application's authentication layer. Do not construct it from browser payloads,
unsigned cookies or caller identity headers.

```ts
import { createBrowserRelay } from "@bc-solutions-coder/telemetry/server";

const relay = createBrowserRelay({
  origin: "https://app.example.com",
  resolveSession: async (request) => {
    const session = await readValidatedSession(request);
    return (
      session && {
        userId: session.userId,
        organizationId: session.organizationId,
        sessionId: session.id,
      }
    );
  },
});
// Route both GET and POST /telemetry to relay.handle(request).
```

The relay shares the registered server settings. Give the browser only a same-origin path.

```ts
import { initializeBrowserTelemetry } from "@bc-solutions-coder/telemetry";

const telemetry = initializeBrowserTelemetry({ relayPath: "/telemetry" });
await telemetry.ready;
telemetry.logger.info("checkout.started", { itemCount: 2 });
const response = await telemetry.fetch("/checkout", { method: "POST", redirect: "error" });
// After the server completes login, logout, or organization selection:
await telemetry.resetContext();
```

Browser fetch preserves the caller's redirect policy. Trace context is added only for an
owned exact origin when the caller selects `redirect: "error"`. Default-follow requests
still work but do not carry trace headers, because browsers cannot inspect each redirect
before forwarding headers. Baggage and caller trace headers are removed. Add explicit
`ownedOrigins` only for destinations you control. The Node wrapper can inspect redirects
and supports correlation through configured Wallow API destinations.

Faro captures navigation/resource timing, web vitals and unexpected browser errors.
`measure(name, value)` adds a performance measurement. There is no console capture.
The relay rejects foreign origins and compressed or oversized bodies, re-sanitizes all
signals and replaces browser identity with validated server context. Anonymous capture
uses a random, signed, one-hour HttpOnly cookie without fingerprinting. Context handshakes
bind buffered data to the current anonymous/user/organization/session combination. A stale
batch is discarded. Callers must reset context after changing the server session.

Browser queues hold at most 256 KiB including in-flight data, with 48 KiB batches, 8 KiB
events, 32 attributes and 1 KiB ordinary values. Flushes have a five-second budget.
The relay has 16 concurrent slots and a shared ten-request-per-second bucket with burst 20.
`stats()` reports loss. Collector failures are discarded and do not fail application actions.
Abrupt tab closure can lose buffered telemetry.

One instance may be active in a document. `dispose()` pauses capture, removes application
error/page listeners, flushes and clears its queue. Faro's performance observers have
browser-document lifetime and are initialized once. Reinitializing after disposal reuses
them and requires the same relay path. Repeated disposal is safe. Relay requests are
excluded from resource capture, so idle export does not generate more telemetry.

`./scripts/check-browser-telemetry-consumer.sh` uses the real Wallow registration HTTP
workflow with synthetic test authentication, waits for collector acknowledgement, and
hands its one-time configuration to an isolated packed Node/browser consumer. Playwright
checks session transitions, errors, redirect behavior and idle export, then queries actual
Loki and Tempo data. This local fixture does not prove a deployed OIDC or Pangolin session.

## Fork and release checks

The 0.2.0 candidate uses @opentelemetry/api 1.10.0, stable SDK packages 3.2.0, experimental packages 0.303.0 and Faro 2.18.0. The fixture uses Node 24, TypeScript 7.1.2, Playwright 1.66.1 and protobufjs 8.8.1. Update the pins and repeat the decoded receiver checks together.

From the repository root, install Chromium through the testing workspace and run `./scripts/check-telemetry-artifact.sh`. It type-checks and runs [the module](scripts/fork-example.mjs) in a temporary npm project with package-owned providers, an existing official Node SDK and disabled export. Existing hosts keep their own exporter, logger bridge and shutdown. Load the module after provider startup. The check also loads the packed browser files in Chromium.

The [fork walkthrough](../../docs/getting-started/observability.md) includes the server and browser setup. Use [the disposable workflow](../../docs/operations/observability-validation.md#disposable-ci-workloads) for registered ingestion and [the post-publication check](../../docs/operations/ci-publication.md#telemetry-release-evidence) for an exact released version.
