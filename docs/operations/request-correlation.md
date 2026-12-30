# Request Correlation

A user reports "it failed when I clicked save". This guide turns that into a specific
backend request you can open in Grafana.

Every error the BFF surfaces to the browser is an `ApiFailure` carrying two correlation
members. They come from different places and answer different questions:

| Member      | Minted by                | Answers                                            |
| ----------- | ------------------------ | -------------------------------------------------- |
| `requestId` | the BFF (`x-request-id`) | *which request* — including ones that never reached the API |
| `traceId`   | the API (OpenTelemetry)  | *which trace* — the span tree Tempo exports        |

Quote both in a bug report. `traceId` takes you straight to a trace; `requestId` is the one
that still exists when there is no trace to take you to.

## The `x-request-id` header

The BFF proxy (`createApiProxy` in `@bc-solutions-coder/sdk/server`) mints a request id
before it does anything else with an incoming request:

- If the caller sent an `x-request-id` the SDK considers usable, it is kept, so an upstream
  gateway's own correlation id survives the trip.
- Otherwise the BFF **generates** one (a UUID).
- A caller-supplied id that fails validation — too long, or carrying whitespace, control
  characters, CR/LF, or markup — is replaced rather than echoed. An id is copied into an
  outbound header and a log line, so a forged one is a header- and log-injection primitive.

The id then travels in both directions:

- **Upstream**: set on the request forwarded to the API. A reactive-401 replay reuses the
  same id, so one logical request stays one correlation key rather than splitting in two.
- **Downstream**: set on the response the browser receives — on *every* exit, including the
  ones the proxy answers itself (a rejected path, an unauthenticated session, a failed CSRF
  check). Those never reach the API, so the request id is the only thing that names them.

Where the BFF synthesizes the response body itself (a CSRF rejection, or a `503` because the
API was unreachable), the id also appears as a `requestId` member inside the problem details
body — such a body has no upstream `traceId` to fall back on.

## Reading the ids in the browser

Both members are on the error every SDK operation rejects with:

```ts
import { isApiFailure } from "@bc-solutions-coder/api-errors";

try {
  await inquiriesCreate({ client, body });
} catch (error) {
  if (isApiFailure(error)) {
    console.error(error.code, { requestId: error.requestId, traceId: error.traceId });
  }
}
```

`requestId` is read off the response header — the parsed body never carries it — and
`traceId` out of the API's problem details body, which the shared problem customizer
(`ProblemContract.Customize`) stamps on every error response:

```json
{
  "type": "about:blank",
  "title": "Internal Server Error",
  "status": 500,
  "detail": "Something went wrong. Try again later.",
  "code": "Server.Error",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

It appears at the **top level**, not nested under `extensions`. The customizer sets
`ProblemDetails.Extensions["traceId"]`, and ASP.NET Core carries `Extensions` as
`[JsonExtensionData]`, so it serializes flattened into the object. `api-errors` reads only
that flattened shape — a body whose `code` and `traceId` sit under a nested `extensions`
object parses as `Client.UnrecognizedResponse` and loses both — so a fork that changes the
problem-details serializer must keep the members at the top level.

Surface both in whatever the user can copy — an error boundary, a toast, a support form.
An id nobody can read is an id nobody will quote. In the shared UI, `FailureBanner` and
`toastFailure` show a `Reference <id>` line with a copy action for transport and 5xx failures
(the trace id when the API answered, the request id when only the BFF did).

## Finding the trace in Grafana

Local Grafana runs at <http://localhost:3001> (admin password from `GF_ADMIN_PASSWORD` in
`docker/.env`). See [Trace your first inquiry](../getting-started/observability.md) for a direct-export walkthrough. With default Aspire wiring the API trace is in Aspire. For a registered inquiry the expected path is browser → Web server → Web client → API server, followed by module, database and message work. A Caddy route directly to the API omits both Web spans. A public peer cannot force sampling. Only allow a BFF that enforces the same policy in `WALLOW_OTLP_TRUSTED_PROXIES`.

1. Open **Explore** and select **Tempo**.
2. Paste the 32 hexadecimal characters of the trace ID. For a W3C traceparent, take the second field between the hyphens.
3. Inspect the sampled server and dependency spans. Check the request time and selected service if a trace is absent.

To find associated logs, select **Loki** and use the trace ID as structured metadata.

```logql
{service_name="wallow-api"} | trace_id="4bf92f3577b34da6a3ce929d0e0e4736"
```

With only a request ID, check the BFF's local request logs and response status. It may have rejected the request before an API call. Missing telemetry can also result from a sampling decision, a disabled exporter or a delivery failure.

## Extending correlation on the backend

Wallow's API does not index `x-request-id` itself: the header arrives, but nothing reads it,
and `traceId` is the id OTel exports traces under. A fork that wants to search Tempo by the
BFF's request id can add middleware that reads the header and tags the current activity, for
example `Activity.Current?.SetTag("wallow.request_id", requestId)`, which makes it queryable
in TraceQL:

```
{ span.wallow.request_id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301" }
```

That is a fork-level choice, not a requirement — the `traceId` route above needs no backend
change at all.

## See also

- [Observability](observability.md) — the Serilog/OpenTelemetry/Grafana LGTM stack
- [Troubleshooting](troubleshooting.md) — common failures and their symptoms
- [BFF Pattern](../integrations/bff-pattern.md) — how the tunnel is put together
