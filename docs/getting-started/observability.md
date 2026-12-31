# Trace your first inquiry

Pick one destination per server. A fresh fork can use the local collector below without a Wallow registration. If your organization already runs a collector, [use its OTLP endpoint](#use-an-existing-collector). For a packaged installation, [choose a Compose mode](../operations/deployment.md#choose-an-observability-mode).

## Run the servers against one local collector

Start from the repository root with the [development prerequisites](developer-guide.md#getting-started)
installed and a disposable database. Stop any running AppHost first. Aspire normally sends
API telemetry to its own dashboard while Web and Auth use Alloy.

Follow [manual Compose](developer-guide.md#manual-compose) through **Prepare the containers**.
Start PostgreSQL, Valkey, Garage and Mailpit. For local Grafana also run the following command.

```bash
docker compose -f docker/docker-compose.yml up -d --wait alloy grafana-lgtm
```

Before starting the servers, export these settings in **each** of three Bash terminals.
The Compose environment file does not configure processes on the host.

```bash
export OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4318
export OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
export OTEL_RESOURCE_ATTRIBUTES=service.namespace=orchard,service.version=local,deployment.environment.name=development
export OTEL_TRACES_SAMPLER_ARG=1
```

In each terminal set the corresponding service name, then run the linked developer guide
commands in order. Trust loopback only on an isolated workstation where you control the BFF.
In production [verify the actual peer](../development/telemetry-contract.md#trace-trust-and-privacy).

| Terminal | Export before starting | Commands to run |
| --- | --- | --- |
| API | `export OTEL_SERVICE_NAME=orchard-api WALLOW_OTLP_TRUSTED_PROXIES=127.0.0.1,::1` | [Prepare the database and start the API](developer-guide.md#manual-compose) including migrations and seeding |
| Auth | `export OTEL_SERVICE_NAME=orchard-auth` | [Start Auth](developer-guide.md#start-the-frontends) on port 3002 |
| Web | `export OTEL_SERVICE_NAME=orchard-web` | [Start Web](developer-guide.md#start-the-frontends) on port 3000 with the seeded OIDC client |

## Find the same request in Grafana

Sign in at <http://localhost:3000> with the development administrator from `api/seed.json`. Open [Dashboard → Inquiries](http://localhost:3000/dashboard/inquiries). Enter fictional contact details such as `fixture@example.invalid`. Select **Web Application**, **$15,000 - $50,000** and **1 - 3 months**. Enter a synthetic message and submit once. Expect a success confirmation. Keep mail local to Mailpit at <http://localhost:8025>.

Sign in to [Grafana](http://localhost:3001) as `admin` with `GF_ADMIN_PASSWORD`. Open **Explore**, select the last 15 minutes and allow a collection interval. Use the data source picker for each query.

In **Loki**, run this LogQL query. Expand the successful submission and copy its `trace_id`.

```logql
{service_name="orchard-api"} |= "inquiry.submitted"
```

| Data source | Query or action | Expected result |
|---|---|---|
| Tempo | Paste the trace ID, or search `{ resource.service.name = "orchard-api" && name = "inquiry.submit" }` | An API request containing the module span and database work. Look for the upstream Web request when the peer is trusted. |
| Prometheus | `sum by (job) (http_server_request_duration_seconds_count{job=~"(.*/)?orchard-api",http_request_method="POST"})` | A cumulative POST count from the duration histogram. |
| Prometheus | `sum by (outcome) (inquiry_submissions_total{job=~"(.*/)?orchard-api"})` | The `accepted` count increased by one. A new process starts a new series. |

Use **Dashboards → Wallow SLO Monitoring** after several observations. A rate needs multiple samples. The direct path has no Faro span. For missing results follow the [diagnostic steps](../operations/observability.md#troubleshooting). Stop the servers with Ctrl+C and run `pnpm backend:infra:down` to retain the named volumes.

## Use an existing collector

Skip the command that starts `alloy grafana-lgtm` and supply your collector's HTTPS OTLP/HTTP base in each terminal, for example `https://collector.example.org:4318`. If required, set `WALLOW_OTLP_HEADERS_FILE` to a per-service, read-only JSON header file. Keep the endpoint free of credentials and signal suffixes. Repeat the request in your existing backend. Its label translation and retention policy may differ. For logs only, set `OTEL_METRICS_EXPORTER=none` and `OTEL_TRACES_EXPORTER=none`. See the [signal catalog](../development/telemetry-contract.md#signal-catalog-v1).

## Register a server and browser

Use this path for a separate app that needs Wallow-managed identity and browser monitoring. An operator must first provision the [independent stack](../operations/observability.md#independent-stack) and configure the API control endpoint, management secret and ingestion URL. The bundled development collector alone provides no registration service.

1. With organization client management access, open **Dashboard → Organizations**, select the organization and find **Applications**. Select **Register application**, enter the client details and check **Enable observability**. For an existing eligible client use **Enable observability** on its row.
2. Select **Copy server configuration** before closing the dialog. Save the four `WALLOW_TELEMETRY_*` values in the server secret store. Wait for **Active**. Set the release to your deployed build and use an enabled environment. Remove any direct OTLP settings from that process. Rotate the credential if the one-time copy is lost.
3. From the Wallow root build the package, then install it in a separate Node 24 project. For a published release use the [registry procedure](../operations/ci-publication.md#telemetry-release-evidence).

```bash
pnpm exec turbo run build --filter=@bc-solutions-coder/telemetry...
consumer="$(mktemp -d)"
pnpm --dir packages/telemetry pack --out "$consumer/telemetry.tgz"
cp packages/telemetry/scripts/fork-example.mjs "$consumer/"
cd "$consumer"
npm init -y
npm install ./telemetry.tgz @opentelemetry/api@1.10.0
```

4. Initialize once per worker after loading its secrets. The example uses a Fetch-compatible server. Mount `handle` for GET and POST on `/telemetry` and POST on `/submit`. Serve the page from the same configured public origin. The sample has an anonymous session. Replace the resolver with a validated server session for signed-in attribution.

```js
import { createBrowserRelay, initializeTelemetry } from "@bc-solutions-coder/telemetry/server";

const telemetry = initializeTelemetry({ strict: true });
const relay = createBrowserRelay({
  origin: "https://shop.example.org",
  resolveSession: async () => undefined,
});
const { submitInquiry } = await import("./fork-example.mjs");
const submit = telemetry.instrument(() => {
  submitInquiry(telemetry.logger, true);
  return new Response(null, { status: 204 });
}, { route: "/submit", parent: "browser" });

export function handle(request) {
  if (new URL(request.url).pathname === "/telemetry") return relay.handle(request);
  if (request.headers.get("origin") !== "https://shop.example.org") {
    return new Response(null, { status: 403 });
  }
  return submit(request);
}
export const close = () => telemetry.shutdown();
```

5. Bundle the browser entry for the page. One click on a synthetic submit action should produce HTTP 204. Call `resetContext()` after session changes, `dispose()` on teardown and the server's `close()` on graceful shutdown.

```js
import { initializeBrowserTelemetry } from "@bc-solutions-coder/telemetry";

const browser = initializeBrowserTelemetry({ relayPath: "/telemetry" });
await browser.ready;
const response = await browser.fetch("/submit", { method: "POST", redirect: "error" });
await browser.flush();
```

Open **Application investigation** in the independent Grafana. Select the registered application, find `inquiry.submitted` under **Server logs and trace links** and open the trace. Expect `browser.request`, the server operation and `inquiry.submit`. Use `service_namespace` for registered server metrics and `app_namespace` for Faro logs. The gateway sets the identity. A browser should contact only its own relay and application endpoints.

[Run the package and registration proofs](../operations/observability-validation.md) before shipping. The local artifact test uses disposable receivers and needs no account.
