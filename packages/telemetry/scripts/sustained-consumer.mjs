import assert from "node:assert/strict";
import { execFile } from "node:child_process";
import { setTimeout as delay } from "node:timers/promises";
import { promisify } from "node:util";
import { chromium } from "playwright";

const run = promisify(execFile);
const ZERO = 0;
const ONE = 1;
const DEFAULT_RATE = 4;
const MAX_RATE = 50;
const DEFAULT_SECONDS = 60;
const MAX_SECONDS = 300;
const EXPECTED_FAILURE = 500;
const EXPECTED_SUCCESS = 200;
const success = process.env.PROOF_SUCCESS === "1";
const path = success ? "/operate?success" : "/operate";
const P50 = 0.5;
const P95 = 0.95;
const P99 = 0.99;
const rate = Number(process.env.PROOF_RATE ?? DEFAULT_RATE);
const seconds = Number(process.env.PROOF_SECONDS ?? DEFAULT_SECONDS);
const origins = [process.env.PUBLIC_ORIGIN, process.env.PROOF_SECOND_ORIGIN].filter(Boolean);
const grafana = process.env.GRAFANA_ORIGIN;
const project = process.env.OBSERVABILITY_PROOF_PROJECT ?? "wallow-245-proof";
const withBrowser = process.env.PROOF_BROWSER !== "0";
const expectedMode = process.env.PROOF_DISABLED === "1" ? "disabled" : "registered";
const data = process.env.OBSERVABILITY_DATA_DIR;
assert.ok(Number.isInteger(rate) && rate >= ONE && rate <= MAX_RATE);
assert.ok(Number.isInteger(seconds) && seconds >= ONE && seconds <= MAX_SECONDS);
assert.ok(origins.length > ZERO && grafana && (expectedMode !== "disabled" || !withBrowser));
const timeout = 15_000;
const parallelism = 32;
const sampleMs = 2000;
const secondMs = 1000;
const percentile = (values, p) =>
  values.toSorted((a, b) => a - b)[Math.ceil(values.length * p) - ONE];
const requests = rate * seconds;
const application = [];
const queries = [];
const peaks = {};
const max = (name, value) => {
  if (Number.isFinite(value)) {
    peaks[name] = Math.max(peaks[name] ?? ZERO, value);
  }
};
async function json(url, method = "GET") {
  const response = await fetch(url, {
    method,
    signal: AbortSignal.timeout(timeout),
    redirect: "error",
  });
  assert.ok(response.ok, `Query failed with ${response.status}`);
  return response.json();
}
async function query(expression) {
  const start = performance.now();
  const result = await json(
    `${grafana}/api/datasources/proxy/uid/prometheus/api/v1/query?query=${encodeURIComponent(expression)}`,
  );
  queries.push(performance.now() - start);
  return result.data.result.map((item) => Number(item.value.at(-ONE)));
}
const producers = (method) =>
  Promise.all(origins.map((origin) => json(`${origin}/producer`, method)));
async function sample() {
  const list = await run("docker", [
    "ps",
    "--filter",
    `label=com.docker.compose.project=${project}`,
    "--format",
    "{{.Names}}",
  ]);
  const names = list.stdout.trim().split("\n");
  assert.ok(names.at(ZERO), "No disposable project found");
  const result = await run("docker", [
    "stats",
    "--no-stream",
    "--format",
    "{{.Name}} {{.CPUPerc}} {{.MemUsage}}",
    ...names,
  ]);
  for (const line of result.stdout.trim().split("\n")) {
    const [name, cpu, usage] = line.split(" ");
    max(`${name}.cpuPercent`, Number(cpu.replace("%", "")));
    const match = /^(?<value>[\d.]+)(?<unit>[KMG]iB)$/u.exec(usage);
    if (match) {
      max(
        `${name}.bytes`,
        Number(match.groups.value) *
          { KiB: 1024, MiB: 1_048_576, GiB: 1_073_741_824 }[match.groups.unit],
      );
    }
  }
  for (const { delivery } of await producers("GET")) {
    max("queueBytes", delivery.queuedBytes);
    max("oldestMs", delivery.oldestAgeMs);
  }
  for (const value of await query(
    "max(otelcol_exporter_queue_size / otelcol_exporter_queue_capacity)",
  )) {
    max("collectorQueueRatio", value);
  }
}
async function disk() {
  if (!data) {
    return;
  }
  const result = await run("du", ["-sb", "--", data]);
  return Number(result.stdout.split("\t").at(ZERO));
}
async function counters() {
  return {
    compactions: await query("sum(tempodb_compaction_blocks_total)"),
    series: await query("sum(prometheus_tsdb_head_series)"),
    streams: await query("sum(loki_ingester_memory_streams)"),
    refusals: await query('sum(wallow_gateway_requests_total{status=~"4..|5.."})'),
    failed: await query('sum({__name__=~"otelcol_exporter_send_failed_.*"})'),
  };
}
const browser = withBrowser ? await chromium.launch() : undefined;
let active = true;
let samples;
let failure;
async function sampleUntilStopped() {
  if (!active) {
    return;
  }
  try {
    await sample();
    await delay(sampleMs);
  } catch (error) {
    failure = error;
    return;
  }
  return sampleUntilStopped();
}
try {
  const pages = browser
    ? await Promise.all(
        origins.map(async (origin) => {
          const page = await browser.newPage();
          await page.goto(origin);
          await page.waitForFunction(() => globalThis.consumerReady);
          return page;
        }),
      )
    : [];
  const baseline = await producers("POST");
  assert.ok(baseline.every((p) => p.mode === expectedMode));
  const before = await counters();
  const startBytes = await disk();
  samples = sampleUntilStopped();
  const started = performance.now();
  let index = ZERO;
  const worker = async () => {
    if (index >= requests || failure) {
      return;
    }
    const current = index++;
    const replica = current % origins.length;
    await delay(Math.max(ZERO, started + (current * secondMs) / rate - performance.now()));
    const start = performance.now();
    let status;
    if (browser) {
      status = await pages[replica].evaluate(async (route) => {
        const response = await globalThis.telemetry.fetch(route, { redirect: "error" });
        return response.status;
      }, path);
    } else {
      const response = await fetch(`${origins[replica]}${path}`, {
        redirect: "error",
        signal: AbortSignal.timeout(timeout),
      });
      await response.arrayBuffer();
      status = response.status;
    }
    assert.equal(status, success ? EXPECTED_SUCCESS : EXPECTED_FAILURE);
    application.push(performance.now() - start);
    return worker();
  };
  await Promise.all(Array.from({ length: Math.min(parallelism, requests) }, () => worker()));
  const elapsedMs = Math.round(performance.now() - started);
  await Promise.all(pages.map((page) => page.evaluate(() => globalThis.telemetry.flush())));
  const after = await producers("POST");
  active = false;
  await samples;
  if (failure) {
    throw failure;
  }
  const endBytes = await disk();
  const result = {
    requests,
    rate,
    seconds,
    elapsedMs,
    mode: expectedMode,
    replicas: origins.length,
    withBrowser,
    success,
    latencyMs: [P50, P95, P99].map((p) => percentile(application, p)),
    queryP95Ms: percentile(queries, P95),
    diskGrowthBytes: data ? endBytes - startBytes : null,
    peaks,
    before,
    after: await counters(),
    baseline,
    producers: after,
  };
  process.stdout.write(`${JSON.stringify(result)}\n`);
  assert.equal(application.length, requests);
  assert.ok(
    after.every((p) => p.delivery.queuedBytes === ZERO),
    "Producer backlog after drain",
  );
  for (const [i, p] of after.slice(ZERO, requests).entries()) {
    const sentToReplica = Math.ceil((requests - i) / origins.length);
    if (withBrowser) {
      assert.ok(p.relay.accepted > baseline[i].relay.accepted, "Missing Faro delivery");
      for (const reason of ["failed", "dropped", "rejected"]) {
        assert.equal(p.relay[reason], baseline[i].relay[reason], `relay ${reason}`);
      }
    }
    for (const [signal, counts] of Object.entries(p.delivery.signals)) {
      const initial = baseline[i].delivery.signals[signal];
      for (const reason of ["dropped", "unknown", "rejected"]) {
        assert.equal(counts[reason], initial[reason], `${signal} ${reason}`);
      }
      if (expectedMode === "disabled") {
        assert.equal(counts.attempted, ZERO);
      } else {
        const minimum = signal === "metrics" ? ONE : sentToReplica;
        assert.ok(counts.accepted - initial.accepted >= minimum, `Missing accepted ${signal}`);
      }
    }
  }
} finally {
  active = false;
  await samples;
  await browser?.close();
}
