// Copied beside the example in a temporary npm project. Never import from the checkout.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { readFile } from "node:fs/promises";
import { createServer } from "node:http";
import { join } from "node:path";
import { chromium } from "playwright";
import protobuf from "protobufjs";

const ZERO = 0;
const ONE = 1;
const TRACE_ID_BYTES = 16;
const OK = 200;
const NO_CONTENT = 204;
const NOT_FOUND = 404;
const CHILD_TIMEOUT_MS = 20_000;

const schema = new protobuf.Root();
schema.resolvePath = (_, path) => join("otlp", path);
const formats = new Map();
for (const [signal, type] of [
  ["logs", "Logs"],
  ["trace", "Trace"],
  ["metrics", "Metrics"],
]) {
  schema.loadSync(`opentelemetry/proto/collector/${signal}/v1/${signal}_service.proto`);
  const name = signal === "trace" ? "traces" : signal;
  formats.set(
    `/v1/${name}`,
    schema.lookupType(`opentelemetry.proto.collector.${signal}.v1.Export${type}ServiceRequest`),
  );
}
const host = `
  import assert from "node:assert/strict";
  import {metrics,trace} from "@opentelemetry/api";
  import {logs} from "@opentelemetry/api-logs";
  import {NodeSDK} from "@opentelemetry/sdk-node";
  const sdk = new NodeSDK({autoDetectResources:false,serviceName:process.env.OTEL_SERVICE_NAME});
  sdk.start();
  try {
    const providers = [trace.getTracerProvider(), metrics.getMeterProvider(), logs.getLoggerProvider()];
    const {sanitizeAttributes} = await import("@bc-solutions-coder/telemetry");
    const {submitInquiry} = await import("./fork-example.mjs");
    const logger = logs.getLogger("orchard.inquiries");
    submitInquiry({info(body, fields) {logger.emit({body,attributes:sanitizeAttributes(fields)});}}, false);
    assert.equal(trace.getTracerProvider(),providers[0]);
    assert.equal(metrics.getMeterProvider(),providers[1]);
    assert.equal(logs.getLoggerProvider(),providers[2]);
  } finally {await sdk.shutdown();}
`;
const standalone = `
  import assert from "node:assert/strict";
  import {initializeTelemetry} from "@bc-solutions-coder/telemetry/server";
  const before = process.listenerCount("uncaughtExceptionMonitor");
  const telemetry = initializeTelemetry({strict:true});
  try {
    assert.equal(telemetry.mode, process.env.EXPECTED_MODE);
    const {submitInquiry} = await import("./fork-example.mjs");
    submitInquiry(telemetry.logger, true);
  } finally {await telemetry.shutdown();}
  assert.equal(process.listenerCount("uncaughtExceptionMonitor"),before);
`;

async function listen(handler) {
  const server = createServer(handler);
  server.listen(ZERO, "127.0.0.1");
  await once(server, "listening");
  return { server, origin: `http://127.0.0.1:${server.address().port}` };
}
function attribute(item, key) {
  return item.attributes.find((pair) => pair.key === key)?.value.stringValue;
}
async function exercise(mode) {
  const received = [];
  const { server, origin } = await listen(async (req, res) => {
    assert.equal(req.headers["content-type"], "application/x-protobuf");
    const chunks = [];
    for await (const chunk of req) {
      chunks.push(chunk);
    }
    received.push(formats.get(req.url).decode(Buffer.concat(chunks)));
    res.writeHead(OK, { "content-type": "application/x-protobuf" }).end();
  });
  try {
    const service = `orchard-${mode}`;
    const child = spawn(
      process.execPath,
      ["--input-type=module", "-e", mode === "host" ? host : standalone],
      {
        env: {
          EXPECTED_MODE: mode,
          OTEL_SERVICE_NAME: service,
          OTEL_EXPORTER_OTLP_ENDPOINT: origin,
          OTEL_EXPORTER_OTLP_PROTOCOL: "http/protobuf",
          OTEL_SDK_DISABLED: String(mode === "disabled"),
          OTEL_LOGS_EXPORTER: "otlp",
          OTEL_METRICS_EXPORTER: "otlp",
          OTEL_TRACES_EXPORTER: "otlp",
        },
        stdio: ["ignore", "ignore", "inherit"],
        timeout: CHILD_TIMEOUT_MS,
      },
    );
    const [code] = await once(child, "exit");
    assert.equal(code, ZERO);
    if (mode === "disabled") {
      assert.equal(received.length, ZERO);
      return;
    }
    const items = (resources, scopes, field) =>
      received
        .flatMap((request) => request[resources] ?? [])
        .flatMap((group) => {
          assert.equal(attribute(group.resource, "service.name"), service);
          return group[scopes].flatMap((scope) => scope[field]);
        });
    const spans = items("resourceSpans", "scopeSpans", "spans");
    const logs = items("resourceLogs", "scopeLogs", "logRecords");
    const metrics = items("resourceMetrics", "scopeMetrics", "metrics").filter(
      (m) => m.name === "inquiry.submissions",
    );
    assert.deepEqual(
      spans.map((s) => s.name),
      ["inquiry.submit"],
    );
    assert.deepEqual(
      logs.map((l) => l.body.stringValue),
      [mode === "host" ? "inquiry.rejected" : "inquiry.submitted"],
    );
    assert.equal(spans[ZERO].traceId.length, TRACE_ID_BYTES);
    assert.deepEqual(logs[ZERO].traceId, spans[ZERO].traceId);
    assert.deepEqual(logs[ZERO].spanId, spans[ZERO].spanId);
    assert.equal(metrics.length, ONE);
    const points = metrics[ZERO].sum.dataPoints;
    assert.equal(points.length, ONE);
    assert.equal(Number(points[ZERO].asDouble || points[ZERO].asInt), ONE);
    for (const item of [spans[ZERO], logs[ZERO], points[ZERO]]) {
      assert.equal(attribute(item, "outcome"), mode === "host" ? "rejected" : "accepted");
    }
  } finally {
    server.close();
  }
}

async function browserCheck() {
  const { createBrowserRelay } = await import("@bc-solutions-coder/telemetry/server");
  const batches = [];
  const browser = await chromium.launch();
  const upstream = await listen(async (req, res) => {
    assert.equal(req.url, "/faro");
    assert.equal(req.headers.authorization, "Bearer test.credential");
    const chunks = [];
    for await (const chunk of req) {
      chunks.push(chunk);
    }
    batches.push(JSON.parse(Buffer.concat(chunks).toString()));
    res.writeHead(NO_CONTENT).end();
  });
  const { server, origin } = await listen(async (req, res) => {
    if (req.url === "/") {
      return res.writeHead(OK, { "content-type": "text/html" }).end("<title>Fork</title>");
    }
    if (/^\/[\w.-]+\.js$/u.test(req.url)) {
      const file = await readFile(join("node_modules/@bc-solutions-coder/telemetry/dist", req.url));
      return res.writeHead(OK, { "content-type": "text/javascript" }).end(file);
    }
    if (req.url !== "/telemetry") {
      return res.writeHead(NOT_FOUND).end();
    }
    assert.equal(req.headers.authorization, undefined);
    const response = await relay.handle(
      new Request(new URL(req.url, origin), {
        method: req.method,
        headers: req.headers,
        ...(req.method === "POST" ? { body: req, duplex: "half" } : {}),
      }),
    );
    res.writeHead(response.status, Object.fromEntries(response.headers));
    res.end(Buffer.from(await response.arrayBuffer()));
  });
  const relay = createBrowserRelay({
    endpoint: upstream.origin,
    credential: "test.credential",
    origin,
    resolveSession: () => Promise.resolve(),
  });
  try {
    const page = await browser.newPage();
    await page.goto(origin);
    await page.evaluate(async (entry) => {
      const { initializeBrowserTelemetry } = await import(entry);
      const client = initializeBrowserTelemetry({ relayPath: "/telemetry" });
      await client.ready;
      client.logger.info("fork.loaded", { email: "PRIVATE@example.test" });
      await client.dispose();
    }, "/index.js");
    assert.ok(
      batches.some(
        (b) => b.meta.session.id && b.logs.some((item) => item.message === "fork.loaded"),
      ),
    );
    assert.ok(!JSON.stringify(batches).includes("PRIVATE"));
  } finally {
    await browser.close();
    upstream.server.close();
    server.close();
  }
}

await exercise("direct");
await exercise("host");
await exercise("disabled");
await browserCheck();
console.log(
  JSON.stringify({
    renamedService: true,
    correlated: true,
    hostSDK: true,
    disabled: true,
    browser: true,
    registeredRelay: true,
  }),
);
