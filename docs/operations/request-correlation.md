# Request correlation

Collect the UTC time, environment, HTTP method, route template, status,
error code and any available references. Avoid copying cookies, tokens,
raw headers, query strings or user data into reports. Client-supplied
identifiers can repeat and do not establish identity.

## Which reference do I have?

| Reference | Source | Where to look |
| --- | --- | --- |
| `x-request-id` / `ApiFailure.requestId` | The SDK BFF proxy reuses a valid inbound ID or generates a UUID. It forwards the ID, reuses it on a 401 replay and echoes it on responses. | BFF and ingress records where the ID was logged. The SDK reads the response header. |
| `X-Correlation-Id` | API `CorrelationIdMiddleware` takes the first supplied value or generates a GUID and adds it to the response. | Serilog `CorrelationId` and activity tag `wallow.correlation_id` when captured. A proxy can filter this header. |
| Problem body `traceId` / `ApiFailure.traceId` | `ProblemContract.Customize` preserves an existing nonempty string, otherwise uses `Activity.Current?.Id` or `HttpContext.TraceIdentifier`. | Keep the full value for diagnostics. Extract the trace segment only when the shape supports it. |
| Exported trace ID | `Activity.TraceId` rendered as 32 hexadecimal characters. | Tempo or another configured trace store, if sampled, exported and retained. |

The [request ID helper](https://github.com/bc-solutions-coder/wallow/blob/main/packages/sdk/src/request-id.ts)
accepts 1–200 ASCII letters, digits, dots, underscores, colons or hyphens.
There is no automatic mapping from this ID to the
[API correlation header](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/Middleware/CorrelationIdMiddleware.cs)
or to a trace ID. Confirm the route actually traverses the BFF. In particular,
the bundled path-based ingress sends `/api` directly to the API.

## Reading the IDs in the browser

Both [failure properties](https://github.com/bc-solutions-coder/wallow/blob/main/packages/api-errors/src/failure.ts)
are optional. For SDK failures, read `error.requestId` and `error.traceId`
after `isApiFailure(error)`. In the browser's network panel look for the
response headers and a top-level `traceId` in the problem body. The
[parser](https://github.com/bc-solutions-coder/wallow/blob/main/packages/api-errors/src/parse.ts)
reads `requestId` from the response header even when a BFF-generated problem
also contains a request ID in the body. A transport failure can have neither ID.

## Finding the trace in Grafana

Local Grafana runs at <http://localhost:3001> (admin password from `GF_ADMIN_PASSWORD` in
`docker/.env`). See [Trace your first inquiry](../getting-started/observability.md) for a direct-export walkthrough. With default Aspire wiring the API trace is in Aspire. For a registered inquiry the expected path is browser → Web server → Web client → API server, followed by module, database and message work. A Caddy route directly to the API omits both Web spans. A public peer cannot force sampling. Only allow a BFF that enforces the same policy in `WALLOW_OTLP_TRUSTED_PROXIES`.

1. For a W3C activity ID such as
   `00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01`, use only
   **`4bf92f3577b34da6a3ce929d0e0e4736`**. This is the second field, between
   the version and span ID. A bare 32-hex trace ID can be used directly.
   An opaque request identifier such as the ASP.NET fallback does not encode
   a trace ID.
2. In the [configured observability stack](observability.md), open Grafana
   Explore, select Tempo and search by **Trace ID** for the relevant period.
   Check the service and timestamps. Follow the recorded spans and search
   corresponding logs by available trace or correlation fields.
3. If the trace is absent, check sampling, exporter configuration, collector
   health and retention. With only a request ID, inspect ingress and BFF
   records, then check API logs by time, route and status. A proxy-generated
   error, an unrecognized body or a lost response can all leave the browser
   without a trace reference, even if the API ran.

To find associated logs, select **Loki** and use the trace ID as structured metadata.

```logql
{service_name="wallow-api"} | trace_id="4bf92f3577b34da6a3ce929d0e0e4736"
```

See [troubleshooting](troubleshooting.md) for service checks and the
[BFF pattern](../integrations/bff-pattern.md) for the proxy flow.
