import { context, metrics, propagation, ROOT_CONTEXT, SpanKind, trace } from "@opentelemetry/api";
import { logs } from "@opentelemetry/api-logs";
import { OTLPLogExporter } from "@opentelemetry/exporter-logs-otlp-proto";
import { OTLPMetricExporter } from "@opentelemetry/exporter-metrics-otlp-proto";
import { OTLPTraceExporter } from "@opentelemetry/exporter-trace-otlp-proto";
import { resourceFromAttributes } from "@opentelemetry/resources";
import { BatchLogRecordProcessor, LoggerProvider } from "@opentelemetry/sdk-logs";
import { MeterProvider, PeriodicExportingMetricReader } from "@opentelemetry/sdk-metrics";
import { NodeSDK } from "@opentelemetry/sdk-node";
import {
  AlwaysOnSampler,
  BatchSpanProcessor,
  ParentBasedSampler,
  TracerProvider,
} from "@opentelemetry/sdk-trace";
import { expect, test } from "vitest";
import { type Receipt, receiveOtlp, trial } from "./otlp-receiver.test-support.js";

function target(base: string, signal: string, instance = trial.instances[0]) {
  return {
    url: `${base}/v1/${signal}`,
    headers: { "x-trial-instance": instance },
    timeoutMillis: trial.timeoutMs,
  };
}

function resource(instance = trial.instances[0]) {
  return resourceFromAttributes({ "service.name": trial.service, "service.instance.id": instance });
}

test("NodeSDK drains one burst, preserves typed fields and excludes jobs from HTTP metrics", async () => {
  const receiver = await receiveOtlp();
  const spans = new OTLPTraceExporter(target(receiver.url, "traces"));
  const events = new OTLPLogExporter(target(receiver.url, "logs"));
  const points = new OTLPMetricExporter(target(receiver.url, "metrics"));
  const sdk = new NodeSDK({
    resource: resource(),
    autoDetectResources: false,
    sampler: new ParentBasedSampler({ root: new AlwaysOnSampler() }),
    spanProcessors: [new BatchSpanProcessor({ exporter: spans })],
    logRecordProcessors: [new BatchLogRecordProcessor({ exporter: events })],
    metricReaders: [
      new PeriodicExportingMetricReader({
        exporter: points,
      }),
    ],
  });
  try {
    sdk.start();
    const tracer = trace.getTracer(trial.scope);
    const logger = logs.getLogger(trial.scope);
    const duration = metrics
      .getMeter(trial.scope)
      .createHistogram("http.server.request.duration", { unit: "s" });
    const parent = propagation.extract(ROOT_CONTEXT, { traceparent: trial.parent });
    const unsampled = tracer.startSpan("trusted", {}, parent);
    expect(unsampled.isRecording()).toBe(false);
    expect(unsampled.spanContext().traceId).toBe(trial.parent.split("-")[1]);
    unsampled.end();
    const correlation = { traceId: "", spanId: "" };
    for (let i = 0; i < trial.requests; i += 1) {
      tracer.startActiveSpan("GET /work", { kind: SpanKind.SERVER }, (span) => {
        duration.record(trial.durationSeconds);
        if (i === 0) {
          correlation.traceId = Buffer.from(span.spanContext().traceId, "hex").toString("base64");
          correlation.spanId = Buffer.from(span.spanContext().spanId, "hex").toString("base64");
          logger.emit({ body: "work.started", attributes: { attempt: trial.attempt } });
        }
        span.end();
      });
    }
    tracer.startSpan(trial.job).end();
    await sdk.shutdown();
    const { posts } = receiver;
    expect(posts.map((p) => p.path).toSorted()).toEqual(["/v1/logs", "/v1/metrics", "/v1/traces"]);
    for (const post of posts) {
      expect(post.contentType).toBe("application/x-protobuf");
      expect(post.encoding).toBeUndefined();
      expect(post.instance).toBe(trial.instances[0]);
      expect(post.bytes).toBeGreaterThan(0);
      expect(post.bytes).toBeLessThanOrEqual(trial.gatewayBytes);
    }
    const body = (signal: string) => posts.find((p) => p.signal === signal)?.body;
    const first = expect.objectContaining({
      name: "GET /work",
      kind: 2,
      startTimeUnixNano: expect.stringMatching(/^\d+$/u),
    });
    expect(body("traces")).toMatchObject({
      resourceSpans: [
        {
          scopeSpans: [
            {
              scope: { name: trial.scope },
              spans: [
                ...Array.from({ length: trial.requests }, () => first),
                { name: trial.job, kind: 1 },
              ],
            },
          ],
        },
      ],
    });
    expect(body("metrics")).toMatchObject({
      resourceMetrics: [
        {
          scopeMetrics: [
            {
              metrics: [
                {
                  name: "http.server.request.duration",
                  unit: "s",
                  histogram: { dataPoints: [{ count: String(trial.requests) }] },
                },
              ],
            },
          ],
        },
      ],
    });
    expect(body("logs")).toMatchObject({
      resourceLogs: [
        {
          scopeLogs: [
            {
              logRecords: [
                {
                  ...correlation,
                  attributes: [{ key: "attempt", value: { intValue: String(trial.attempt) } }],
                },
              ],
            },
          ],
        },
      ],
    });
  } finally {
    context.disable();
    trace.disable();
    propagation.disable();
    metrics.disable();
    logs.disable();
    await receiver.close();
  }
});

const scenarios = ["partial", "throttle", "stall", "default-size", "smaller-batches"] as const;

// Each oversized fixture has one resource, one scope and a single instrument.
function batchLength({ signal, body }: Receipt) {
  if (signal === "traces") {
    const batch = body as { resourceSpans: [{ scopeSpans: [{ spans: unknown[] }] }] };
    return batch.resourceSpans[0].scopeSpans[0].spans.length;
  }
  if (signal === "logs") {
    const batch = body as { resourceLogs: [{ scopeLogs: [{ logRecords: unknown[] }] }] };
    return batch.resourceLogs[0].scopeLogs[0].logRecords.length;
  }
  interface Counter {
    sum: { dataPoints: unknown[] };
  }
  const batch = body as { resourceMetrics: [{ scopeMetrics: [{ metrics: [Counter] }] }] };
  return batch.resourceMetrics[0].scopeMetrics[0].metrics[0].sum.dataPoints.length;
}

function checkDelivery(posts: Receipt[], scenario: (typeof scenarios)[number]) {
  if (scenario === "smaller-batches") {
    expect(posts).toHaveLength(3);
    for (const post of posts) {
      expect(post.bytes).toBeLessThanOrEqual(trial.gatewayBytes);
    }
    expect(posts.reduce((sum, post) => sum + batchLength(post), 0)).toBe(trial.oversizedRecords);
    return;
  }
  expect(posts).toHaveLength(scenario === "throttle" ? 2 : 1);
  if (scenario === "throttle") {
    expect(posts[1].body).toEqual(posts[0].body);
    expect(posts[1].at - posts[0].at).toBeGreaterThanOrEqual(trial.retryAfterSeconds * 1000 - 20);
  }
  // The permissive receiver measures what would hit the real gateway.
  if (scenario === "default-size") {
    expect(posts[0].bytes).toBeGreaterThan(trial.gatewayBytes);
  }
}

test.each(scenarios)("characterizes trace export on %s", async (reply) => {
  const large = reply === "default-size" || reply === "smaller-batches";
  const receiver = await receiveOtlp(large ? "ok" : reply);
  const instance = trial.instances[1];
  const exporter = new OTLPTraceExporter({
    ...target(receiver.url, "traces", instance),
    timeoutMillis: reply === "stall" ? 500 : trial.timeoutMs,
  });
  const provider = new TracerProvider({
    resource: resource(instance),
    spanProcessors: [
      new BatchSpanProcessor({
        exporter,
        ...(reply === "smaller-batches" ? { maxExportBatchSize: 64 } : {}),
      }),
    ],
  });
  try {
    const tracer = provider.getTracer(trial.scope);
    if (large) {
      const attributes = Object.fromEntries(
        Array.from({ length: 8 }, (_, i) => [`key${i}`, "x".repeat(1024)]),
      );
      for (let i = 0; i < trial.oversizedRecords; i += 1) {
        tracer.startSpan("large", { attributes }).end();
      }
    } else {
      tracer.startSpan("work").end();
    }
    const flush = provider.forceFlush();
    await (reply === "stall" ? expect(flush).rejects.toBeDefined() : flush);
    // An automatic full batch can already be in flight when the processor
    // flushes its remaining queue. Wait for that exporter work as well.
    await exporter.forceFlush();
    checkDelivery(receiver.posts, reply);
    expect(receiver.posts[0]?.instance).toBe(instance);
    if (reply === "stall") {
      await expect.poll(() => receiver.aborted).toEqual(["traces"]);
    }
  } finally {
    await provider.shutdown();
    await receiver.close();
  }
});

test.each(scenarios)("characterizes log and metric shutdown on %s", async (reply) => {
  const large = reply === "default-size" || reply === "smaller-batches";
  const receiver = await receiveOtlp(large ? "ok" : reply);
  const options = (signal: string) => ({
    ...target(receiver.url, signal),
    timeoutMillis: reply === "stall" ? 500 : trial.timeoutMs,
  });
  const batch = reply === "smaller-batches" ? { maxExportBatchSize: 64 } : {};
  const events = new OTLPLogExporter(options("logs"));
  const points = new OTLPMetricExporter(options("metrics"));
  const loggerProvider = new LoggerProvider({
    resource: resource(),
    processors: [new BatchLogRecordProcessor({ exporter: events, ...batch })],
  });
  const meterProvider = new MeterProvider({
    resource: resource(),
    readers: [new PeriodicExportingMetricReader({ exporter: points, ...batch })],
  });
  try {
    const logger = loggerProvider.getLogger(trial.scope);
    const count = meterProvider.getMeter(trial.scope).createCounter("work");
    const body = large ? "x".repeat(8192) : "work";
    for (let index = 0; index < (large ? trial.oversizedRecords : 1); index += 1) {
      logger.emit({ body, attributes: { index } });
      count.add(1, { index, payload: body });
    }
    await Promise.all([loggerProvider.shutdown(), meterProvider.shutdown()]);
    if (reply === "stall") {
      await expect.poll(() => receiver.aborted.toSorted()).toEqual(["logs", "metrics"]);
    }
    for (const signal of ["logs", "metrics"]) {
      checkDelivery(
        receiver.posts.filter((p) => p.signal === signal),
        reply,
      );
    }
  } finally {
    await receiver.close();
  }
});
