import { createServer } from "node:http";
import { once } from "node:events";
import { expect, test, vi } from "vitest";
import { trace } from "@opentelemetry/api";
import { HTTP_BUCKETS } from "./limits.js";
import { receiveOtlp, trial } from "./otlp-receiver.test-support.js";
import { initializeTelemetry } from "./server.js";

test("exports correlated failures and recursively removes sensitive values", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({
    endpoint: receiver.url,
    credential: "test.secret",
    environment: "test",
    release: "1.0.0",
  });
  try {
    const handler = telemetry.instrument(
      async () => {
        telemetry.logger.info("work.started", {
          count: 3,
          nested: [{ password: "PASSWORD-MARKER", email: "EMAIL-MARKER", count: 4 }],
          url: "https://example.com/work?token=QUERY-MARKER",
        });
        throw new Error("EXCEPTION-MARKER user@example.com");
      },
      { route: "/work" },
    );
    await expect(handler(new Request("http://localhost/work?token=URL-MARKER"))).rejects.toThrow(
      "EXCEPTION-MARKER",
    );
    await telemetry.shutdown();
    const exported = JSON.stringify(receiver.posts.map((post) => post.body));
    expect(exported).toContain("work.started");
    expect(exported).toContain("exception.unexpected");
    expect(exported).toContain('"traceId"');
    for (const marker of [
      "PASSWORD-MARKER",
      "EMAIL-MARKER",
      "QUERY-MARKER",
      "URL-MARKER",
      "EXCEPTION-MARKER",
      "user@example.com",
    ]) {
      expect(exported).not.toContain(marker);
    }
    expect(telemetry.stats().exported).toBeGreaterThan(0);
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test("keeps application work successful while a collector rejects data and the buffer overflows", async () => {
  const collector = createServer((_request, response) => response.writeHead(401).end());
  collector.listen(0, "127.0.0.1");
  await once(collector, "listening");
  const address = collector.address();
  if (address === null || typeof address === "string") {
    throw new Error("No TCP listener");
  }
  const telemetry = initializeTelemetry({
    endpoint: `http://127.0.0.1:${address.port}`,
    credential: "test.secret",
  });
  try {
    const attrs = Object.fromEntries(
      Array.from({ length: 32 }, (_, i) => [`field${i}`, "x".repeat(1024)]),
    );
    for (let i = 0; i < 1200; i += 1) {
      telemetry.logger.info("buffer.load", attrs);
    }
    expect(telemetry.stats().queuedBytes).toBeLessThanOrEqual(8 * 1024 * 1024);
    expect(telemetry.stats().dropped).toBeGreaterThan(0);
    const handle = telemetry.instrument(() => new Response("working"), { route: "/health" });
    const response = await handle(new Request("http://localhost/health"));
    expect(await response.text()).toBe("working");
    await telemetry.shutdown();
    expect(telemetry.stats().failed).toBeGreaterThan(0);
    expect(telemetry.stats().queuedBytes).toBe(0);
  } finally {
    await telemetry.shutdown();
    collector.close();
  }
});

test("distinguishes handled errors and captures a repeated unexpected Error only once", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({
    endpoint: receiver.url,
    credential: "test.secret",
  });
  try {
    telemetry.captureException(new Error("validation"), true);
    const failure = new Error("crash");
    telemetry.captureException(failure);
    telemetry.captureException(failure);
    await telemetry.shutdown();
    const output = JSON.stringify(receiver.posts.map((post) => post.body));
    expect(output.match(/exception\.unexpected/gu)).toHaveLength(1);
    expect(output.match(/exception\.handled/gu)).toHaveLength(1);
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test("marks returned server errors as failed spans and removes IPv6 values", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({
    endpoint: receiver.url,
    credential: "test.secret",
  });
  try {
    telemetry.logger.info("network.detail", {
      nested: [{ detail: "2001:db8::1234", url: "http://[2001:db8::1234]/work" }],
    });
    const handler = telemetry.instrument(() => new Response("failed", { status: 500 }), {
      route: "/failed",
    });
    const result = await handler(new Request("http://localhost/failed"));
    expect(result.status).toBe(500);
    await telemetry.shutdown();
    const received = receiver.posts.map((post) => post.body);
    const failedSpan = expect.objectContaining({ status: { code: 2 } });
    const scope = expect.objectContaining({ spans: [failedSpan] });
    const resource = expect.objectContaining({ scopeSpans: [scope] });
    expect(received).toContainEqual(expect.objectContaining({ resourceSpans: [resource] }));
    expect(JSON.stringify(received)).not.toContain("2001:db8");
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test("follows redirects without propagating trace context to an unowned destination", async () => {
  const seen: (string | string[] | undefined)[] = [];
  const outside = createServer((request, response) => {
    seen.push(request.headers.traceparent);
    response.end("arrived");
  });
  outside.listen(0, "127.0.0.1");
  await once(outside, "listening");
  const outsideAddress = outside.address();
  if (outsideAddress === null || typeof outsideAddress === "string") {
    throw new Error("No TCP listener");
  }
  const owned = createServer((request, response) => {
    seen.push(request.headers.traceparent);
    response.writeHead(302, { location: `http://127.0.0.1:${outsideAddress.port}/target` }).end();
  });
  owned.listen(0, "127.0.0.1");
  await once(owned, "listening");
  const ownedAddress = owned.address();
  if (ownedAddress === null || typeof ownedAddress === "string") {
    throw new Error("No TCP listener");
  }
  const origin = `http://127.0.0.1:${ownedAddress.port}`;
  const telemetry = initializeTelemetry({
    endpoint: origin,
    credential: "test.secret",
    ownedOrigins: [origin],
  });
  try {
    const result = await telemetry.trace("redirect", () => telemetry.fetch(`${origin}/redirect`));
    expect(await result.text()).toBe("arrived");
    expect(seen[0]).toMatch(/^00-/u);
    expect(seen[1]).toBeUndefined();
  } finally {
    await telemetry.shutdown();
    owned.close();
    outside.close();
  }
});

test("sends streaming uploads once and replays only explicit reusable bodies on redirects", async () => {
  const received: string[] = [];
  const server = createServer(async (request, response) => {
    let body = "";
    for await (const chunk of request) {
      body += String(chunk);
    }
    received.push(body);
    if (request.url === "/redirect") {
      response.writeHead(307, { location: "/target" }).end();
    } else {
      response.end("received");
    }
  });
  server.listen(0, "127.0.0.1");
  await once(server, "listening");
  const address = server.address();
  if (address === null || typeof address === "string") {
    throw new Error("No TCP listener");
  }
  const origin = `http://127.0.0.1:${address.port}`;
  const telemetry = initializeTelemetry({ endpoint: origin, credential: "test.secret" });
  function streaming(path: string): Request {
    const body = new ReadableStream<Uint8Array>({
      start(controller) {
        controller.enqueue(new TextEncoder().encode("streamed"));
        controller.close();
      },
    });
    const init = { method: "POST", body, duplex: "half" };
    return new Request(`${origin}${path}`, init);
  }
  try {
    const direct = await telemetry.fetch(streaming("/target"));
    expect(await direct.text()).toBe("received");
    await expect(telemetry.fetch(streaming("/redirect"))).rejects.toThrow("cannot be replayed");
    const replayed = await telemetry.fetch(`${origin}/redirect`, {
      method: "POST",
      body: "reusable",
    });
    expect(await replayed.text()).toBe("received");
    expect(received).toEqual(["streamed", "streamed", "reusable", "reusable"]);
  } finally {
    await telemetry.shutdown();
    server.close();
  }
});

test("batches 15 requests and one job into a trace batch and one cumulative metric export", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
  try {
    const handle = telemetry.instrument(() => new Response(null), {
      route: "/work",
      parent: "browser",
    });
    const request = new Request("http://localhost/work", {
      headers: { traceparent: trial.parent },
    });
    await Promise.all(Array.from({ length: trial.requests }, () => handle(request)));
    await telemetry.trace(trial.job, () => undefined);
    await telemetry.shutdown();
    const { posts } = receiver;
    const spans = posts.filter((post) => post.signal === "traces");
    const points = posts.filter((post) => post.signal === "metrics");
    expect(spans).toHaveLength(1);
    expect(points).toHaveLength(1);
    expect(posts).toHaveLength(2);
    expect(
      posts.every(
        (post) => post.contentType === "application/x-protobuf" && post.encoding === undefined,
      ),
    ).toBe(true);
    const traceId = Buffer.from(trial.parent.split("-")[1] ?? "", "hex").toString("base64");
    expect(spans[0]?.body).toMatchObject({
      resourceSpans: [
        {
          scopeSpans: [
            {
              spans: [
                ...Array.from({ length: trial.requests }, () => ({
                  name: "GET /work",
                  traceId,
                  kind: 2,
                })),
                { name: trial.job, kind: 1 },
              ],
            },
          ],
        },
      ],
    });
    expect(points[0]?.body).toMatchObject({
      resourceMetrics: [
        {
          scopeMetrics: [
            {
              metrics: [
                {
                  name: "http.server.request.duration",
                  unit: "s",
                  histogram: {
                    aggregationTemporality: 2,
                    dataPoints: [{ count: String(trial.requests) }],
                  },
                },
              ],
            },
          ],
        },
      ],
    });
    expect(telemetry.stats().queuedBytes).toBe(0);
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test.each([0, 1])(
  "measures HTTP independently of sampling and internal jobs at ratio %d",
  async (ratio) => {
    const receiver = await receiveOtlp();
    vi.stubEnv("OTEL_TRACES_SAMPLER_ARG", String(ratio));
    const telemetry = initializeTelemetry({
      endpoint: receiver.url,
      credential: "test.secret",
      strict: true,
    });
    try {
      const request = new Request("https://example.test/work/private?token=PRIVATE", {
        method: "POST",
      });
      const handle = (status: number) =>
        telemetry.instrument(() => new Response(null, { status }), { route: "/work/{id}" })(
          request,
        );
      await handle(200);
      await telemetry.flush();
      await Promise.all([
        ...Array.from({ length: 90 }, () => handle(200)),
        ...Array.from({ length: 10 }, () => handle(500)),
        ...Array.from({ length: 25 }, () => telemetry.trace("job.work", () => undefined)),
      ]);
      await telemetry.shutdown();
      const metrics = receiver.posts.filter(({ signal }) => signal === "metrics");
      const point = (count: number, status: number) => ({
        count: String(count),
        explicitBounds: HTTP_BUCKETS,
        attributes: expect.arrayContaining([
          { key: "http.request.method", value: { stringValue: "POST" } },
          { key: "http.route", value: { stringValue: "/work/{id}" } },
          { key: "url.scheme", value: { stringValue: "https" } },
          { key: "http.response.status_code", value: { intValue: String(status) } },
        ]),
      });
      const cumulative = (...dataPoints: unknown[]) => ({
        resourceMetrics: [
          {
            scopeMetrics: [
              {
                metrics: [
                  {
                    name: "http.server.request.duration",
                    unit: "s",
                    histogram: { aggregationTemporality: 2, dataPoints },
                  },
                ],
              },
            ],
          },
        ],
      });
      expect(metrics[0]?.body).toMatchObject(cumulative(point(1, 200)));
      expect(metrics.at(-1)?.body).toMatchObject(cumulative(point(91, 200), point(10, 500)));
      expect(telemetry.stats().signals.traces.accepted).toBe(ratio * 126);
      expect(telemetry.stats().signals.logs.accepted).toBe(10);
      expect(JSON.stringify(receiver.posts)).not.toContain("PRIVATE");
    } finally {
      vi.unstubAllEnvs();
      await telemetry.shutdown();
      await receiver.close();
    }
  },
);

test.each([0, 1])(
  "honors only trusted W3C sampling and isolates concurrent requests at ratio %d",
  async (ratio) => {
    const receiver = await receiveOtlp();
    vi.stubEnv("OTEL_TRACES_SAMPLER_ARG", String(ratio));
    const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
    try {
      const incomingId = "1".repeat(32);
      const zeroId = "0".repeat(32);
      const supplied = (flags: string, id = incomingId) => `00-${id}-${"2".repeat(16)}-${flags}`;
      const run = async (parent: "trusted" | "browser" | "none", traceparent: string) => {
        const handler = telemetry.instrument(
          async () => {
            const before = trace.getActiveSpan()?.spanContext();
            await Promise.resolve();
            const after = trace.getActiveSpan()?.spanContext();
            telemetry.logger.info("request.done");
            return Response.json({
              traceId: after?.traceId,
              flags: after?.traceFlags,
              spanId: after?.spanId,
              before: before?.spanId,
            });
          },
          { parent, route: "/route" },
        );
        const response = await handler(
          new Request("https://example.test/route", {
            headers: { traceparent, baggage: "secret", tracestate: "key=secret" },
          }),
        );
        return response.json();
      };
      const requests = await Promise.all([
        run("trusted", supplied("00")),
        run("trusted", supplied("01")),
        run("browser", supplied("00")),
        run("browser", supplied("01")),
        run("none", supplied("01")),
        run("trusted", supplied("ff")),
        run("trusted", supplied("01", zeroId)),
      ]);
      expect(requests.map((r) => r.flags)).toEqual([0, 1, ratio, ratio, ratio, ratio, ratio]);
      const spanIds = requests.map((r) => r.spanId);
      expect(new Set(spanIds).size).toBe(7);
      expect(requests.every((r) => r.spanId === r.before)).toBe(true);
      expect(requests.slice(0, 4).every((r) => r.traceId === incomingId)).toBe(true);
      expect(requests.slice(4).every((r) => r.traceId !== incomingId && r.traceId !== zeroId)).toBe(
        true,
      );
      expect(trace.getActiveSpan()).toBeUndefined();
      await telemetry.shutdown();
      expect(JSON.stringify(receiver.posts)).not.toContain("secret");
      expect(telemetry.stats().signals.traces.accepted).toBe(1 + ratio * 5);
    } finally {
      vi.unstubAllEnvs();
      await telemetry.shutdown();
      await receiver.close();
    }
  },
);

test("sanitizes SDK-generated span data and keeps a server 404 unset", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
  try {
    const handler = telemetry.instrument(() => {
      const span = trace.getActiveSpan();
      span?.setAttribute("url.full", "https://app/PRIVATE");
      span?.setAttribute("db.statement", "SELECT PRIVATE");
      span?.recordException(new Error("PRIVATE email@example.org"));
      span?.addEvent("PRIVATE details", { "request.header": "PRIVATE", count: 2 });
      span?.addLink({
        context: { traceId: "a".repeat(32), spanId: "b".repeat(16), traceFlags: 1 },
        attributes: { cookie: "PRIVATE" },
      });
      return new Response(null, { status: 404 });
    }, {});
    await handler(new Request("https://app/PRIVATE"));
    await telemetry.shutdown();
    const output = JSON.stringify(receiver.posts);
    expect(output).not.toContain("PRIVATE");
    expect(output).not.toContain("email@example.org");
    expect(receiver.posts.find((p) => p.signal === "traces")?.body).toMatchObject({
      resourceSpans: [
        {
          scopeSpans: [
            {
              spans: [
                {
                  name: "GET",
                  kind: 2,
                  status: {},
                  events: [{ name: "exception" }, { name: "event" }],
                  links: [
                    { attributes: [{ key: "cookie", value: { stringValue: "[redacted]" } }] },
                  ],
                },
              ],
            },
          ],
        },
      ],
    });
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test(
  "splits large SDK spans into bounded, decodable record batches",
  { timeout: 15000 },
  async () => {
    const receiver = await receiveOtlp();
    const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
    try {
      const tracer = trace.getTracer("size.test");
      const fields = Object.fromEntries(
        Array.from({ length: 16 }, (_, i) => [`field${i}${"a".repeat(108)}`, i]),
      );
      for (let i = 0; i < 40; i += 1) {
        const span = tracer.startSpan("load.work");
        for (let j = 0; j < 16; j += 1) {
          span.addEvent("load.event", fields);
        }
        span.end();
      }
      await telemetry.flush();
      await telemetry.shutdown();
      expect(receiver.posts.length).toBeGreaterThan(1);
      expect(
        receiver.posts.every(
          (post) => post.signal === "traces" && post.bytes <= trial.gatewayBytes,
        ),
      ).toBe(true);
      expect(telemetry.stats().signals.traces).toMatchObject({ accepted: 40, dropped: 0 });
    } finally {
      await telemetry.shutdown();
      await receiver.close();
    }
  },
);

test("exports one client span per attempt and separates HTTP errors from intentional cancellation", async () => {
  const receiver = await receiveOtlp();
  const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
  try {
    const send = vi
      .fn()
      .mockResolvedValueOnce(
        new Response(null, { status: 302, headers: { location: "/redirected" } }),
      )
      .mockResolvedValueOnce(new Response(null, { status: 400 }))
      .mockRejectedValueOnce(new TypeError("PRIVATE network error"))
      .mockRejectedValueOnce(new DOMException("PRIVATE cancellation", "AbortError"));
    vi.stubGlobal("fetch", send);
    const response = await telemetry.fetch("https://app/start");
    expect(response.status).toBe(400);
    await expect(telemetry.fetch("https://app/unavailable")).rejects.toThrow("network error");
    await expect(
      telemetry.fetch("https://app/cancel", { signal: AbortSignal.abort() }),
    ).rejects.toThrow("cancellation");
    vi.unstubAllGlobals();
    await telemetry.shutdown();
    expect(receiver.posts).toHaveLength(1);
    const success = { name: "GET", kind: 3, status: {} };
    const failure = { ...success, status: { code: 2 } };
    expect(receiver.posts[0]?.body).toMatchObject({
      resourceSpans: [{ scopeSpans: [{ spans: [success, failure, failure, success] }] }],
    });
    expect(JSON.stringify(receiver.posts)).not.toContain("PRIVATE");
  } finally {
    vi.unstubAllGlobals();
    await telemetry.shutdown();
    await receiver.close();
  }
});
