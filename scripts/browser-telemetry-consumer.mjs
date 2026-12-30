import assert from "node:assert/strict";
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { createBrowserRelay, initializeTelemetry } from "@bc-solutions-coder/telemetry/server";

// Disposable external application. Session transitions here are synthetic server-owned fixtures.
const configured = JSON.parse(
  await readFile(new URL("configuration.json", import.meta.url), "utf8"),
);
const registration = configured.application;
const bridge = process.env.PROOF_CONTROL_URL;
const apiEndpoint = configured.apiEndpoint;
const options = {
  allowHttp: true,
  endpoint: configured.endpoint,
  credential: configured.credential,
  environment: configured.environment,
  release: configured.release,
  ownedOrigins: [apiEndpoint],
};
const secret = configured.credential;
let session;
const relay =
  process.env.OTEL_SDK_DISABLED === "true"
    ? undefined
    : createBrowserRelay({
        ...options,
        origin: process.env.PUBLIC_ORIGIN,
        resolveSession: async () => session,
      });
const telemetry = initializeTelemetry(options);
let traceId;
const operation = telemetry.instrument(
  async (request) => {
    traceId = request.headers.get("traceparent")?.split("-")[1];
    telemetry.logger.info("external.operation", { email: "PRIVATE-MARKER@example.com" });
    if (new URL(request.url).searchParams.has("success")) {
      return new Response("synthetic success");
    }
    const result = await telemetry.fetch(`${apiEndpoint}/proof/failure`);
    assert.equal(result.status, 500);
    return new Response("expected fixture failure", { status: result.status });
  },
  { route: "/operate", parent: "browser" },
);
const root = new URL("node_modules/@bc-solutions-coder/telemetry/dist/", import.meta.url);
const html = `<!doctype html><title>External telemetry consumer</title><button id="crash">Unexpected error</button>
<script type="module">
import { initializeBrowserTelemetry } from '/dist/index.js';
import { crash } from '/proof.js';
window.telemetry = initializeBrowserTelemetry({ relayPath: '/telemetry' });
await window.telemetry.ready;
document.querySelector('#crash').onclick = crash;
window.consumerReady = true;
</script>`;
async function query(url) {
  const result = await fetch(url);
  if (!result.ok) {
    return { status: result.status };
  }
  return result.json();
}
const server = createServer(async (incoming, outgoing) => {
  try {
    const url = new URL(incoming.url, process.env.PUBLIC_ORIGIN);
    const chunks = [];
    for await (const chunk of incoming) {
      chunks.push(chunk);
    }
    const body = Buffer.concat(chunks);
    const request = new Request(url, {
      method: incoming.method,
      headers: incoming.headers,
      ...(body.length > 0 ? { body } : {}),
    });
    let response;
    if (url.pathname === "/telemetry") {
      response = relay ? await relay.handle(request) : new Response(null, { status: 404 });
    } else if (url.pathname === "/proof.js") {
      response = new Response("export function crash(){throw new Error('PRIVATE-ERROR-MARKER')}", {
        headers: { "content-type": "text/javascript" },
      });
    } else if (url.pathname === "/operate") {
      response = await operation(request);
    } else if (url.pathname === "/session" && request.method === "POST") {
      const action = await request.text();
      session =
        action === "logout"
          ? undefined
          : {
              userId: "fixture-user",
              organizationId: action === "switch" ? "fixture-org-two" : "fixture-org-one",
              sessionId: "fixture-session",
            };
      response = new Response(null, { status: 204 });
    } else if (url.pathname === "/redirect") {
      response = Response.redirect(`${url.origin}/ok`);
    } else if (url.pathname === "/external-redirect") {
      response = Response.redirect(`${process.env.OTHER_ORIGIN}/ok`);
    } else if (url.pathname === "/ok") {
      response = Response.json({ ok: true });
    } else if (url.pathname === "/producer") {
      if (request.method === "POST") {
        await telemetry.flush();
      }
      response = Response.json({
        mode: telemetry.mode,
        delivery: telemetry.stats(),
        relay: relay?.stats(),
      });
    } else if (url.pathname === "/proof") {
      await telemetry.flush();
      const selector = `{app_namespace="${registration}"}`;
      const logs = await query(
        `${bridge}/loki/api/v1/query_range?query=${encodeURIComponent(selector)}&limit=1000`,
      );
      const serverLogs = await query(
        `${bridge}/loki/api/v1/query_range?query=${encodeURIComponent(`{service_namespace="${registration}"}`)}&limit=1000`,
      );
      const trace = traceId ? await query(`${bridge}/api/traces/${traceId}`) : {};
      const apiLogs = await query(
        `${bridge}/loki/api/v1/query_range?query=${encodeURIComponent(`{service_namespace="${configured.apiApplication}"}`)}&limit=1000`,
      );
      const serverTrace = await query(`${bridge}/api/traces/${configured.serverTrace}`);
      const serialized = JSON.stringify({ logs, serverLogs, trace, apiLogs, serverTrace });
      assert.ok(!serialized.includes(secret));
      response = Response.json({
        registration,
        apiApplication: configured.apiApplication,
        sourceContext: configured.sourceContext,
        apiLogs,
        serverTrace,
        serverTraceId: configured.serverTrace,
        traceId,
        logs,
        serverLogs,
        trace,
        relay: relay?.stats(),
      });
    } else if (/^\/dist\/(?:index|faro-privacy-[A-Za-z0-9_-]+)\.js$/u.test(url.pathname)) {
      const artifact = await readFile(new URL(url.pathname.slice("/dist/".length), root), "utf8");
      assert.ok(!artifact.includes(secret));
      response = new Response(artifact, { headers: { "content-type": "text/javascript" } });
    } else if (url.pathname === "/") {
      response = new Response(html, { headers: { "content-type": "text/html" } });
    } else {
      response = new Response(null, { status: 404 });
    }
    outgoing.writeHead(response.status, Object.fromEntries(response.headers));
    outgoing.end(Buffer.from(await response.arrayBuffer()));
  } catch (error) {
    process.stderr.write(
      `${error.name}: external consumer request failed (${error.cause?.code ?? "unknown"})\n`,
    );
    outgoing.writeHead(500).end();
  }
});
if (!process.env.PROOF_SECOND_ORIGIN) {
  createServer((request, response) => {
    response.writeHead(200, {
      "access-control-allow-origin": process.env.PUBLIC_ORIGIN,
      "content-type": "application/json",
    });
    response.end(
      JSON.stringify({
        ok: true,
        traceparent: request.headers.traceparent,
        baggage: request.headers.baggage,
      }),
    );
  }).listen(Number(new URL(process.env.OTHER_ORIGIN).port), "127.0.0.1");
}
server.listen(Number(new URL(process.env.PUBLIC_ORIGIN).port), "127.0.0.1", () =>
  process.stdout.write("consumer ready\n"),
);
