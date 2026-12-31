import { afterEach, expect, test, vi } from "vitest";
import { createDelivery } from "./bounded-export.js";
import { readTelemetryConfig } from "./configuration.js";
import { receiveOtlp, trial } from "./otlp-receiver.test-support.js";
import { initializeTelemetry } from "./server.js";

afterEach(() => {
  vi.unstubAllGlobals();
});

function setup() {
  return createDelivery(
    readTelemetryConfig({ endpoint: "https://collector", credential: "test.secret" }, {}),
  );
}

test("accounts for an exact 1 MiB payload, oversize and the shared 8 MiB admission limit", () => {
  const delivery = setup();
  const item = {};
  expect(delivery.reserve("logs", item, trial.gatewayBytes)).toBe(true);
  expect(delivery.reserve("logs", {}, trial.gatewayBytes + 1)).toBe(false);
  expect(delivery.reserve("traces", {}, trial.gatewayBytes)).toBe(true);
  expect(delivery.reserve("metrics", {}, trial.gatewayBytes)).toBe(true);
  expect(delivery.reserve("logs", {}, trial.gatewayBytes)).toBe(true);
  expect(delivery.reserve("traces", {}, 1)).toBe(false);
  expect(delivery.stats()).toMatchObject({
    queuedBytes: 8 * trial.gatewayBytes,
    signals: { logs: { oversized: 1 }, traces: { overflow: 1 } },
  });
  delivery.release(item);
  expect(delivery.reserve("traces", {}, 1)).toBe(true);
  delivery.abort();
  expect(delivery.stats().queuedBytes).toBe(0);
});

test("counts partial rejection in records and never retries an OTLP partial success", async () => {
  const receiver = await receiveOtlp("partial");
  const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
  try {
    const handle = telemetry.instrument(
      () => {
        telemetry.logger.info("test.one");
        telemetry.logger.info("test.two");
        return new Response();
      },
      { route: "/partial" },
    );
    await handle(new Request("https://app/partial"));
    await telemetry.shutdown();
    expect(telemetry.stats().signals).toMatchObject({
      logs: { attempted: 1, accepted: 1, rejected: 1, retries: 0 },
      traces: { attempted: 1, accepted: 0, rejected: 1, retries: 0 },
      metrics: { attempted: 1, accepted: 0, rejected: 1, retries: 0 },
    });
    expect(receiver.posts).toHaveLength(3);
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test("honors Retry-After on the same destination and batch", async () => {
  const receiver = await receiveOtlp("throttle");
  const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
  try {
    telemetry.logger.info("retries.checked");
    await telemetry.shutdown();
    const [first, second] = receiver.posts;
    expect(second.body).toEqual(first.body);
    expect(second.at - first.at).toBeGreaterThanOrEqual(trial.retryAfterSeconds * 1000 - 20);
    expect(telemetry.stats().signals.logs).toMatchObject({ attempted: 2, retries: 1, accepted: 1 });
  } finally {
    await telemetry.shutdown();
    await receiver.close();
  }
});

test.each([400, 401, 403, 413, 415, 307, 308, 429, 502, 503, 504])(
  "never follows redirects or retries permanent errors or delays beyond budget for HTTP %d",
  async (status) => {
    const send = vi.fn(
      async () =>
        new Response(null, {
          status,
          headers: { "retry-after": "30", location: "https://untrusted" },
        }),
    );
    vi.stubGlobal("fetch", send);
    const delivery = setup();
    expect(await delivery.send("logs", new Uint8Array(1), 1)).toBe(false);
    expect(send).toHaveBeenCalledExactlyOnceWith(
      "https://collector/v1/logs",
      expect.objectContaining({ redirect: "manual" }),
    );
    expect(delivery.stats().signals.logs).toMatchObject({
      attempted: 1,
      retries: 0,
      dropped: 1,
      accepted: 0,
    });
  },
);

test("classifies warning-only and malformed acknowledgements separately", async () => {
  const send = vi
    .fn()
    .mockResolvedValueOnce(
      new Response(new Uint8Array([10, 3, 18, 1, 97]), {
        headers: { "content-type": "application/x-protobuf" },
      }),
    )
    .mockResolvedValueOnce(
      new Response("invalid", { headers: { "content-type": "application/x-protobuf" } }),
    )
    .mockRejectedValueOnce(new Error("socket closed after write"));
  vi.stubGlobal("fetch", send);
  const delivery = setup();
  const body = new Uint8Array(1);
  expect(await delivery.send("logs", body, 1)).toBe(true);
  expect(await delivery.send("logs", body, 2)).toBe(false);
  expect(await delivery.send("logs", body, 3)).toBe(false);
  expect(delivery.stats().signals.logs).toMatchObject({
    attempted: 3,
    retries: 0,
    accepted: 1,
    warnings: 1,
    unknown: 5,
  });
});

test(
  "aborts all in-flight signals against a stalled server within one shutdown budget",
  { timeout: 12000 },
  async () => {
    const receiver = await receiveOtlp("stall");
    const telemetry = initializeTelemetry({ endpoint: receiver.url, credential: "test.secret" });
    try {
      const handle = telemetry.instrument(
        () => {
          telemetry.logger.info("waiting");
          return new Response();
        },
        { route: "/stall" },
      );
      await handle(new Request("https://app/stall"));
      // Race two timers on the same event loop so a descheduled worker cannot
      // look like multiple sequential five-second shutdown budgets.
      let timer: NodeJS.Timeout | undefined;
      const deadline = new Promise<void>((_, reject) => {
        timer = setTimeout(() => reject(new Error("Shared shutdown deadline exceeded")), 5500);
      });
      try {
        const first = telemetry.shutdown();
        expect(telemetry.shutdown()).toBe(first);
        await Promise.race([first, deadline]);
      } finally {
        clearTimeout(timer);
      }
      await expect
        .poll(() => receiver.aborted.toSorted(), { timeout: 3000 })
        .toEqual(["logs", "metrics", "traces"]);
      expect(telemetry.stats().queuedBytes).toBe(0);
      for (const stats of Object.values(telemetry.stats().signals)) {
        expect(stats).toMatchObject({ unknown: 1, accepted: 0, dropped: 0 });
      }
    } finally {
      await telemetry.shutdown();
      await receiver.close();
    }
  },
);
