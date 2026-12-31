# @bc-solutions-coder/logger

Private workspace structured logging for browser apps and their servers. Add
`"@bc-solutions-coder/logger": "workspace:*"` to a consuming workspace package.
Browser code imports the root entry. Server ingestion and structured logging use
`./server`. The telemetry package owns all OpenTelemetry SDKs and network export.

Use this browser logger for an app with a same-origin log route. A registered browser
using the [Faro relay](../telemetry/README.md) should send each event only through Faro.

```ts
import { createLogger } from "@bc-solutions-coder/logger";

const logger = createLogger({ service: "example-web", endpoint: "/logs" });
logger.info("form.submitted", { form: "contact" });
logger.child({ feature: "settings" }).warn("save.failed", { attempt: 1 });
await logger.flush();
logger.dispose();
```

The default minimum level is `info`. A buffer holds at most 200 events, flushes at 20,
and uses a five-second timer in the browser. Overflow drops the oldest events and
reports a `logger.dropped` count. Children share the buffer, timer, and lifecycle
listeners. `dispose()` stops those listeners without flushing or preventing later calls.

Fetch delivery uses same-origin credentials. Failures are logged to the console,
discard the failed batch, and pause transport for 30 seconds. `pagehide` attempts a
beacon send, which confirms queueing rather than delivery. For a CSRF-protected route,
supply `getCsrfToken`. Fetch uses the header and beacon uses the batch body.

Mount one ingest handler and retain it across requests so its rate limiter persists.

```ts
import { createLogIngestHandler } from "@bc-solutions-coder/logger/server";
import { initializeTelemetry } from "@bc-solutions-coder/telemetry/server";

const telemetry = initializeTelemetry({ serviceName: "example-web" });

export const handleLogs = createLogIngestHandler({
  service: "example-web",
  allowedOrigins: ["https://example.com"],
  sink: (records) => {
    for (const { level, event } of records) {
      telemetry.logger[level](event, { source: "browser" });
    }
  },
});
```

Pass a trusted runtime address resolver as `clientAddress` to separate rate-limit
buckets. Without it, all callers share the `unknown` bucket. The default limit is
60 requests per minute per client per handler instance. Requests count after method
and origin checks, even if payload validation or authorization later fails.
An empty origin allowlist rejects all requests. Supply `authorize(request, batch)`
when the app requires session or CSRF validation, and `context(request)` for trusted
user and tenant IDs. The handler does not infer authentication from its route name.

Ingestion rejects invalid methods, origins, rates, and payloads with 400, 403, 405, 413,
or 429 and a JSON reason. Valid batches return 204 even if the sink fails. By default,
the console receives only receipt time, service, severity and event key. A custom sink
receives additional browser-supplied fields, so forward only fields you explicitly trust.
The example follows the same policy as `createTelemetryHost().sink`.

Use the direct server logger for local console events.

```ts
import { createServerLogger } from "@bc-solutions-coder/logger/server";

const logger = createServerLogger({ service: "example-server" });
logger.info("worker.started", { queue: "notifications" });
```

Direct server logging is immediate and defaults to console output. Use
`telemetry.logger` from [the server integration](../telemetry/README.md) for correlated
records. Replace `otlpEndpoint`, `emitOtlp` and JSON payload helpers with that integration.
Call `await telemetry.shutdown()` once from the host shutdown hook.

The server entry also exports `createRateLimiter`, `parseLogBatch` and `redactAttrs`.
Custom sinks receive records after key-based redaction. Arrays, deeply nested data,
exception messages and stacks can still contain secrets. Avoid sensitive input.
A rejected sink promise produces a generic warning. Synchronous callbacks on the direct
logger may throw.

For a complete worker and browser setup, follow the [fork example](../../docs/getting-started/observability.md). Choose a single sink for each event. An existing OpenTelemetry host can supply its own sink and retain ownership of its providers.
