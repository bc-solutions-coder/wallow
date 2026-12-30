import { trace } from "@opentelemetry/api";
import { RandomIdGenerator } from "@opentelemetry/sdk-trace";
import { afterEach, expect, test, vi } from "vitest";
import { readTelemetryConfig } from "./configuration.js";
import { receiveOtlp, mountedHeaders } from "./otlp-receiver.test-support.js";
import { initializeTelemetry, checkTelemetryConfig, createTelemetryHost } from "./server.js";

afterEach(() => {
  vi.unstubAllEnvs();
  vi.restoreAllMocks();
});

const registered = {
  WALLOW_TELEMETRY_ENDPOINT: "https://gateway.test",
  WALLOW_TELEMETRY_CREDENTIAL: "registration.secret",
  WALLOW_TELEMETRY_RELEASE: "v1",
  WALLOW_TELEMETRY_ENVIRONMENT: "staging",
};
const standard = { OTEL_EXPORTER_OTLP_ENDPOINT: "https://collector.example/otlp" };

test("resolves disabled, registered and direct with exact suffixes and a limited resource", () => {
  expect(readTelemetryConfig({}, {}).mode).toBe("disabled");
  expect(
    readTelemetryConfig({}, { ...standard, ...registered, OTEL_SDK_DISABLED: "true" }).mode,
  ).toBe("disabled");
  expect(readTelemetryConfig({}, registered)).toMatchObject({
    mode: "registered",
    targets: {
      traces: {
        url: "https://gateway.test/v1/traces",
        headers: {
          authorization: "Bearer registration.secret",
          "x-wallow-environment": "staging",
          "x-wallow-release": "v1",
        },
      },
    },
    relay: { url: "https://gateway.test/faro" },
  });
  const direct = readTelemetryConfig(
    { serviceName: "fallback" },
    {
      ...standard,
      OTEL_EXPORTER_OTLP_LOGS_ENDPOINT: "https://collector.example/otlp/v1/logs",
      OTEL_SERVICE_NAME: "shop",
      OTEL_RESOURCE_ATTRIBUTES:
        "service.namespace=fork,deployment.environment.name=test,service.version=v1,host.name=PRIVATE",
      OTEL_TRACES_SAMPLER_ARG: "0.1",
      OTEL_EXPORTER_OTLP_HEADERS: "Authorization=Bearer%20secret",
    },
  );
  expect(direct).toMatchObject({
    mode: "direct",
    service: "shop",
    namespace: "fork",
    environment: "test",
    release: "v1",
    ratio: 0.1,
    targets: {
      logs: {
        url: "https://collector.example/otlp/v1/logs",
        headers: { authorization: "Bearer secret" },
      },
    },
  });
  expect(JSON.stringify(direct)).not.toContain("PRIVATE");
  expect(direct.relay).toBeUndefined();
  expect(
    readTelemetryConfig(
      {},
      { OTEL_EXPORTER_OTLP_ENDPOINT: "http://private", WALLOW_OTLP_ALLOW_HTTP: "true" },
    ).mode,
  ).toBe("direct");
});

test.each([
  { ...registered, ...standard },
  { ...registered, WALLOW_TELEMETRY_CREDENTIAL: "" },
  { ...registered, WALLOW_TELEMETRY_RELEASE: "" },
  { ...registered, WALLOW_TELEMETRY_ENVIRONMENT: "unregistered" },
  { ...registered, OTEL_METRICS_EXPORTER: "none" },
  { ...standard, OTEL_EXPORTER_OTLP_TRACES_ENDPOINT: "https://elsewhere/v1/traces" },
  { ...standard, OTEL_EXPORTER_OTLP_LOGS_PROTOCOL: "grpc" },
  { ...standard, OTEL_EXPORTER_OTLP_HEADERS: "X-Test=bad%0avalue" },
  { ...standard, OTEL_EXPORTER_OTLP_HEADERS: "Host=bad" },
  { ...standard, OTEL_EXPORTER_OTLP_HEADERS: "X-Test=value", WALLOW_OTLP_HEADERS_FILE: "unused" },
  { ...standard, OTEL_TRACES_SAMPLER_ARG: "2" },
  { ...standard, OTEL_TRACES_SAMPLER: "always_on" },
  { OTEL_EXPORTER_OTLP_ENDPOINT: "http://remote.example" },
  { OTEL_EXPORTER_OTLP_ENDPOINT: "https://user:password@remote.example" },
  { OTEL_EXPORTER_OTLP_ENDPOINT: "https://collector/v1/logs" },
  { OTEL_EXPORTER_OTLP_ENDPOINT: "https://collector?key=value" },
  { OTEL_EXPORTER_OTLP_LOGS_ENDPOINT: "https://only.example/v1/logs" },
])("rejects ambiguous or unsafe configuration %#", (env) => {
  expect(() => readTelemetryConfig({}, env)).toThrow("Invalid or conflicting");
});

test("invalid settings do not create providers or expose secrets", async () => {
  vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", "https://user:PRIVATE@example.com");
  const warn = vi.spyOn(console, "warn").mockImplementation(() => {});
  const before = process.listenerCount("uncaughtExceptionMonitor");
  expect(() => checkTelemetryConfig()).toThrow("Invalid or conflicting");
  const telemetry = initializeTelemetry();
  try {
    expect(telemetry.mode).toBe("disabled");
    expect(process.listenerCount("uncaughtExceptionMonitor")).toBe(before);
    expect(warn).toHaveBeenCalledTimes(1);
    expect(JSON.stringify(warn.mock.calls)).not.toContain("PRIVATE");
    expect(await telemetry.trace("job", () => true)).toBe(true);
  } finally {
    await telemetry.shutdown();
  }
});

test("a mounted header file authenticates a logs-only destination and never leaks to diagnostics", async () => {
  const file = await mountedHeaders();
  const receiver = await receiveOtlp();
  const { path } = file;
  const info = vi.spyOn(console, "info").mockImplementation(() => {});
  try {
    await file.write({ "x-trial-instance": "expected", authorization: "Bearer PRIVATE" });
    vi.stubEnv("WALLOW_OTLP_HEADERS_FILE", path);
    vi.stubEnv("OTEL_EXPORTER_OTLP_ENDPOINT", receiver.url);
    vi.stubEnv("OTEL_METRICS_EXPORTER", "none");
    vi.stubEnv("OTEL_TRACES_EXPORTER", "none");
    expect(checkTelemetryConfig()).toMatchObject({ mode: "direct", signals: ["logs"] });
    const telemetry = initializeTelemetry({ strict: true });
    try {
      await telemetry.instrument(
        () => {
          telemetry.logger.info("checkout.completed");
          return new Response();
        },
        { route: "/checkout" },
      )(new Request("https://app/checkout"));
      await telemetry.shutdown();
      expect(receiver.posts).toMatchObject([{ path: "/v1/logs", instance: "expected" }]);
      expect(telemetry.stats().signals).toMatchObject({
        logs: { configured: true, accepted: 1 },
        traces: { configured: false },
        metrics: { configured: false },
      });
      expect(JSON.stringify(info.mock.calls)).not.toContain("PRIVATE");
    } finally {
      await telemetry.shutdown();
    }
    await file.write({ authorization: "x".repeat(16384) });
    expect(() => checkTelemetryConfig()).toThrow();
  } finally {
    await receiver.close();
    await file.close();
  }
});

test("only registered hosts expose a relay, with the validated public origin and the same server lifecycle", async () => {
  const receiver = await receiveOtlp();
  const options = {
    serviceName: "shop",
    ownedUrls: [],
    publicUrl: "https://shop.example/",
    resolveSession: async () => undefined,
    resolveOrigin: () => "https://shop.example",
  };
  const request = new Request("http://private/telemetry");
  const disabled = createTelemetryHost(options);
  const unavailable = await disabled.relay(request);
  expect(unavailable.status).toBe(404);
  await disabled.shutdown();
  for (const [key, value] of Object.entries(registered)) {
    vi.stubEnv(key, value);
  }
  vi.stubEnv("WALLOW_TELEMETRY_ENDPOINT", receiver.url);
  const host = createTelemetryHost(options);
  try {
    expect(host.browserEnabled).toBe(true);
    const handshake = await host.relay(request);
    expect(handshake.status).toBe(200);
    const rejected = await host.relay(
      new Request(request, { method: "POST", headers: { origin: "https://untrusted" } }),
    );
    expect(rejected.status).toBe(403);
    const result = { response: new Response(null, { status: 201 }), extra: true };
    expect(await host.run(request, "/work", async () => result)).toBe(result);
    const ids = new RandomIdGenerator();
    const id = ids.generateTraceId();
    const target = "/api/v1/inquiries";
    const call = async (method: string, route: string, origin: string) => {
      const headers = { traceparent: `00-${id}-${ids.generateSpanId()}-01`, origin };
      const input = new Request(`http://private${route}`, { method, headers });
      const output = await host.run(input, route, async () => ({
        response: new Response(),
        id: trace.getActiveSpan()?.spanContext().traceId,
      }));
      return output.id;
    };
    expect(await call("POST", target, "https://shop.example")).toBe(id);
    expect(await call("POST", target, "https://untrusted")).not.toBe(id);
    expect(await call("GET", target, "https://shop.example")).not.toBe(id);
    expect(await call("POST", "/other", "https://shop.example")).not.toBe(id);
    await host.shutdown();
    expect(host.stats().signals.traces.accepted).toBe(5);
  } finally {
    await host.shutdown();
    await receiver.close();
  }
});
