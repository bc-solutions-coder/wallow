# Frontend Logging

Both apps expose a single page logger. A registered host with a configured public origin selects the same-origin Faro relay. Other deployments use the local browser queue and log ingest route described below. The server chooses one path at render time. The browser never receives an ingestion credential.

## Recording an event from a page

Each app owns one logger, a module singleton at `src/shared/lib/log.ts`:

```ts
import { log } from "@shared/lib/log";

log.info("form.submitted", { outcome: "accepted" });
log.error("bff.logout.failed", {}, error);
```

The four methods (`debug`, `info`, `warn`, `error`) share one signature —
`(event, attrs?, error?)`. `child(attrs)` returns a logger that stamps extra attributes on every
record while sharing the same buffer, so a child's records interleave with its parent's in one
batch rather than racing two buffers to the same route.

Nothing here throws into the page and nothing returns a value you must handle. A page's behaviour
never changes because telemetry is down.

Use the [signal catalog](telemetry-contract.md#signal-catalog-v1) to choose fields. A valid client event can still lose attributes at the server privacy filter. Use one owner for each event. The API records the successful inquiry, so the page should not count it again.

### Event names

`event` is a **name**: dotted, lowercase, low-cardinality, groupable.

| Good                | Bad                                    |
| ------------------- | -------------------------------------- |
| `form.submitted`    | `"User submitted the signup form"`     |
| `bff.logout.failed` | `"logout failed for user 91f2…"`       |
| `logger.dropped`    | `"dropped 14 events"`                  |

The wire format enforces it with `/^[a-z][a-z0-9]*(?:[._-][a-z0-9]+)*$/u`, and a rejected name
fails the whole batch with a 400. Anything that varies per occurrence goes in `attrs`, where it
costs one attribute rather than one metric series.

### Attributes are redacted before they are buffered

Attribute keys are matched case-insensitively as a **substring** against
`DEFAULT_REDACT_KEYS` — `password`, `token`, `secret`, `authorization`, `cookie`, `email` — and
replaced with `[redacted]`. So `newPassword` and `password_confirmation` are both covered. The
pass walks nested values, and a consumer can supply its own list via `redact`.

This is a floor, not a classifier. Do not put anything you would not want in a collector into
`attrs` and rely on the list to catch it.

## What reaches the collector

The browser sends a named event to the selected local endpoint. The legacy ingest handler uses the peer IP for rate limits and the server session for authorization. The app adapter forwards only severity, event name and a browser source indicator. Caller text, IPs, cookies and arbitrary attributes never become trusted server context.

## Server-side logging

Use the current host logger. For example, in a Web server module call `serverLog.info("bff.session_store.selected", { stateless: true })`. The provider associates an active span automatically. The safe console sink remains available when export is disabled.

## Configuration

See [Telemetry for a fork](telemetry-contract.md) for environment variables and registered browser setup. The web relay is `/bff/telemetry`. Auth serves `/telemetry` under its configured base path. The following sections describe the local fallback.

## The ingest route

Both apps mount the **same** handler; neither reimplements a guard.

| App           | Path        | CSRF                                                      |
| ------------- | ----------- | --------------------------------------------------------- |
| `wallow-web`  | `/bff/logs` | Yes — it holds a session, so it verifies the session token |
| `wallow-auth` | `/logs`     | No — it holds no session, so there is no token to check    |

**CSRF is not the control this endpoint needs**, and treating it as one is how an ingest route
ends up unprotected in the app that has no session. The controls that actually apply are the same
in both apps:

- **An origin allowlist**, and it is load-bearing rather than advisory. `Origin` is a forbidden
  header name, so page script cannot forge it, and it is the one guard that survives the
  `sendBeacon` path where no header can be set. Both apps resolve it per request to the origin
  _this request was addressed to_ — the classic Origin-versus-target check, which needs no
  logging-specific configuration and honours a trusted reverse proxy's `x-forwarded-proto`
  (gated by `WALLOW_TRUSTED_PROXIES`, the same list that gates `x-forwarded-for`).
- **Payload caps that reject rather than truncate.** The default is 64 KiB, which is
  `sendBeacon`'s own quota: a batch the browser would refuse to queue is a batch the server
  refuses to read.
- **A per-IP rate limit**, because the route is unauthenticated by design. Its key is the address
  the host supplies, never one off the wire — a caller who can choose the key has no limit.

A valid batch answers `204` regardless of collector health. The guards still return real
`405`/`403`/`413`/`429`/`400`; only a sink failure is swallowed.

## When logs are sent

| Trigger                   | Transport                                             |
| ------------------------- | ----------------------------------------------------- |
| Buffer reaches 20 events  | `fetch(..., { keepalive: true })`                     |
| Every 5 s                 | `fetch(..., { keepalive: true })`                     |
| `visibilitychange` hidden | `fetch(..., { keepalive: true })`                     |
| `pagehide`                | `navigator.sendBeacon` — the terminal flush           |
| `log.flush()`             | `fetch(..., { keepalive: true })`                     |

`visibilitychange` → hidden carries most of the load: it fires on tab switch, app switch, and the
mobile discard path that never fires `pagehide` at all. `pagehide` is the last call and takes the
beacon, which is the only transport a browser promises to finish after the document is gone.
`sendBeacon` cannot set headers, so on that path a CSRF token rides in the body instead; the
handler accepts it from either place.

## Three failure rules

A logger that fails loudly is worse than no logger.

1. **A transport error never calls the logger.** It falls back to `console.warn` and disables
   transport for a backoff window (30 s by default). The failed events are deliberately **not**
   requeued — a requeue turns one unreachable route into a buffer that refills itself every window
   and never drains, and the records are not lost to the person who can act on them: they are on
   the console, which is where a broken telemetry path belongs.
2. **The buffer drops oldest on overflow.** The ceiling is 200 events; past it the oldest are
   discarded and the next batch is prepended with a `logger.dropped` warn carrying `{ count }`.
   A long-lived tab with a dead ingest route never grows without bound.
3. **Nothing throws into the page.** Every method returns `void` or `Promise<void>`.

## Where `console` is still correct

`console` is not banned outright — it is the right call in two places, both outside the app
runtime:

- **Inside the logger itself**, for the transport-failure fallback. Rule 1 above.
- **In Playwright setup and other build/test tooling**, which has no app server to post to and
  whose output belongs on the terminal.

Everything rendered or served by an app goes through the logger.

## How this fits the platform's observability

The API and Node servers use OTLP/HTTP protobuf by default. See [Observability](../operations/observability.md) for queries and [Request Correlation](../operations/request-correlation.md) for request IDs.
