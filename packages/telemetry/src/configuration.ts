import { randomUUID } from "node:crypto";
import { closeSync, constants, fstatSync, openSync, readSync } from "node:fs";
import { LIMITS } from "./limits.js";

export interface TelemetryOptions {
  /** Registered server endpoint. For direct export use OTEL_EXPORTER_OTLP_ENDPOINT. */
  endpoint?: string;
  credential?: string;
  environment?: string;
  release?: string;
  /** Used when OTEL_SERVICE_NAME is absent. */
  serviceName?: string;
  /** Exact HTTP origins to which trace context may be sent. */
  ownedOrigins?: readonly string[];
  /** Permit HTTP to isolated non-loopback test and Compose endpoints. */
  allowHttp?: boolean;
  /** Reject bad settings at initialization instead of continuing with export disabled. */
  strict?: boolean;
}

const SIGNALS = ["logs", "traces", "metrics"] as const;
export type Signal = (typeof SIGNALS)[number];
type Mode = "disabled" | "direct" | "registered";
export interface ExportTarget {
  url: string;
  headers: Record<string, string>;
}
export interface TelemetryConfig {
  mode: Mode;
  service: string;
  namespace: string;
  environment: string;
  release: string;
  instance: string;
  ratio: number;
  targets: Partial<Record<Signal, ExportTarget>>;
  relay?: ExportTarget & { credential: string };
  ownedOrigins: ReadonlySet<string>;
}

const identifier = /^[A-Za-z0-9_.-]{1,128}$/u;
const invalid = (): never => {
  throw new Error("Invalid or conflicting OpenTelemetry settings");
};
const START = 0;
const FIRST = 1;
const NO_CHANCE = 0;
const FULL = 1;
const deny =
  /^(?:host|connection|transfer-encoding|content-(?:length|type|encoding)|keep-alive|upgrade|expect|te|trailer|proxy-.*|cookie|set-cookie|baggage|traceparent|tracestate)$/iu;
const protocol = "http/protobuf";

function pairs(value: string | undefined): [string, string][] {
  if (!value) {
    return [];
  }
  return value.split(",").map((item) => {
    const split = item.indexOf("=");
    if (split < FIRST) {
      return invalid();
    }
    return [item.slice(START, split).trim(), decodeURIComponent(item.slice(split + FIRST).trim())];
  });
}

function readHeaders(path: string): [string, unknown][] {
  const descriptor = openSync(path, constants.O_RDONLY | constants.O_NONBLOCK);
  try {
    const info = fstatSync(descriptor);
    if (!info.isFile() || info.size > LIMITS.headerBytes) {
      return invalid();
    }
    const bytes = Buffer.alloc(LIMITS.headerBytes + FIRST);
    const size = readSync(descriptor, bytes);
    if (size !== info.size) {
      return invalid();
    }
    const data: unknown = JSON.parse(bytes.toString("utf8", START, size));
    if (!data || typeof data !== "object" || Array.isArray(data)) {
      return invalid();
    }
    return Object.entries(data);
  } finally {
    closeSync(descriptor);
  }
}

function headers(file?: string, inline?: string): Record<string, string> {
  if (file && inline) {
    return invalid();
  }
  const result = new Map<string, string>();
  let bytes = START;
  for (const [key, value] of file ? readHeaders(file) : pairs(inline)) {
    const name = key.toLowerCase();
    if (
      !/^[a-z0-9!#$%&'*+.^_`|~-]+$/u.test(name) ||
      deny.test(name) ||
      result.has(name) ||
      typeof value !== "string" ||
      !value.trim() ||
      !/^[\u0020-\u007E]+$/u.test(value)
    ) {
      return invalid();
    }
    bytes += name.length + value.length;
    if (bytes > LIMITS.headerBytes || result.size >= LIMITS.attributes) {
      return invalid();
    }
    result.set(name, value);
  }
  return Object.fromEntries(result);
}

function normalize(url: string, allowHttp: boolean): URL {
  const target = new URL(url);
  const isolated = allowHttp || ["localhost", "127.0.0.1", "[::1]"].includes(target.hostname);
  if (
    (target.protocol !== "https:" && !(isolated && target.protocol === "http:")) ||
    target.username ||
    target.password ||
    url.includes("?") ||
    url.includes("#")
  ) {
    return invalid();
  }
  return target;
}

function rootRatio(env: Record<string, string | undefined>) {
  const text = env.OTEL_TRACES_SAMPLER_ARG;
  const sampler = env.OTEL_TRACES_SAMPLER;
  if (sampler && sampler !== "parentbased_traceidratio") {
    return invalid();
  }
  if (!text) {
    return FULL;
  }
  const ratio = Number(text);
  if (!/^(?:0(?:\.\d+)?|1(?:\.0+)?)$/u.test(text) || ratio < NO_CHANCE || ratio > FULL) {
    return invalid();
  }
  return ratio;
}

export function disabledTelemetry(serviceName?: string): TelemetryConfig {
  return {
    mode: "disabled",
    service: serviceName && identifier.test(serviceName) ? serviceName : "wallow-node",
    namespace: "wallow",
    release: "unknown",
    environment: "unknown",
    instance: "",
    ratio: NO_CHANCE,
    ownedOrigins: new Set(),
    targets: {},
  };
}

function resolve(
  options: TelemetryOptions,
  env: Record<string, string | undefined>,
): TelemetryConfig {
  const disabled = disabledTelemetry(options.serviceName);
  if (env.OTEL_SDK_DISABLED?.toLowerCase() === "true") {
    return disabled;
  }
  const endpoint = options.endpoint ?? env.WALLOW_TELEMETRY_ENDPOINT;
  const credential = options.credential ?? env.WALLOW_TELEMETRY_CREDENTIAL;
  const environment = options.environment ?? env.WALLOW_TELEMETRY_ENVIRONMENT;
  const release = options.release ?? env.WALLOW_TELEMETRY_RELEASE;
  const registered = Boolean(
    endpoint || credential || env.WALLOW_TELEMETRY_RELEASE || env.WALLOW_TELEMETRY_ENVIRONMENT,
  );
  const direct = env.OTEL_EXPORTER_OTLP_ENDPOINT;
  const file = env.WALLOW_OTLP_HEADERS_FILE;
  const inline = env.OTEL_EXPORTER_OTLP_HEADERS;
  const signalSettings = SIGNALS.map((signal) => {
    const upper = signal.toUpperCase();
    const prefix = `OTEL_EXPORTER_OTLP_${upper}_`;
    return {
      signal,
      enabled: env[`OTEL_${upper}_EXPORTER`],
      url: env[`${prefix}ENDPOINT`],
      protocol: env[`${prefix}PROTOCOL`],
      headers: env[`${prefix}HEADERS`],
    };
  });
  if (
    registered &&
    (direct ||
      file ||
      inline ||
      signalSettings.some((s) => s.enabled || s.url || s.headers || s.protocol))
  ) {
    return invalid();
  }
  const standard = env.OTEL_EXPORTER_OTLP_PROTOCOL;
  if (standard && standard !== protocol) {
    return invalid();
  }
  if (!registered && !direct) {
    if (
      file ||
      inline ||
      signalSettings.some((s) => s.url || s.headers || (s.enabled && s.enabled !== "none"))
    ) {
      return invalid();
    }
    return disabled;
  }
  const allowHttp = options.allowHttp ?? env.WALLOW_OTLP_ALLOW_HTTP?.toLowerCase() === "true";
  const base = normalize(endpoint || direct || "", allowHttp).href.replace(/\/+$/u, "");
  if (/\/v1\/(?:metrics|logs|traces)$/u.test(base)) {
    return invalid();
  }
  const resource = new Map(pairs(env.OTEL_RESOURCE_ATTRIBUTES));
  const config: TelemetryConfig = {
    mode: registered ? "registered" : "direct",
    service: env.OTEL_SERVICE_NAME || options.serviceName || disabled.service,
    namespace: resource.get("service.namespace") ?? "wallow",
    environment: environment ?? resource.get("deployment.environment.name") ?? "production",
    release: release ?? resource.get("service.version") ?? "unknown",
    instance: randomUUID(),
    targets: {},
    ratio: rootRatio(env),
    ownedOrigins: new Set(
      (options.ownedOrigins ?? []).map((origin) => {
        const url = normalize(origin, true);
        if (url.pathname !== "/") {
          return invalid();
        }
        return url.origin;
      }),
    ),
  };
  if (
    ![config.service, config.namespace, config.environment, config.release].every((value) =>
      identifier.test(value),
    )
  ) {
    return invalid();
  }
  let common = headers(file, inline);
  if (registered) {
    if (
      !endpoint ||
      !credential ||
      !["development", "test", "staging", "production"].includes(config.environment) ||
      !/^[A-Za-z0-9_-]{1,128}\.[A-Za-z0-9_-]{1,512}$/u.test(credential) ||
      (!options.endpoint && (!environment || !release))
    ) {
      return invalid();
    }
    common = {
      authorization: `Bearer ${credential}`,
      "x-wallow-environment": config.environment,
      "x-wallow-release": config.release,
    };
    config.relay = { credential, url: `${base}/faro`, headers: common };
  }
  for (const item of signalSettings) {
    const url = `${base}/v1/${item.signal}`;
    if (
      (item.url && normalize(item.url, allowHttp).href !== url) ||
      (item.protocol && item.protocol !== protocol)
    ) {
      return invalid();
    }
    if ((file && item.headers) || (item.enabled && !["none", "otlp"].includes(item.enabled))) {
      return invalid();
    }
    if (item.enabled !== "none") {
      config.targets[item.signal] = {
        url,
        headers: item.headers ? headers(file, item.headers) : common,
      };
    }
  }
  return Object.keys(config.targets).length > START ? config : disabled;
}

/** Strict validation for CI. Never carry remote URLs, raw file errors or credentials in diagnostics. */
export function readTelemetryConfig(
  options: TelemetryOptions = {},
  env: Record<string, string | undefined> = process.env,
): TelemetryConfig {
  try {
    return resolve(options, env);
  } catch {
    return invalid();
  }
}

export function checkTelemetryConfig(options: TelemetryOptions = {}) {
  const { mode, service, environment, release, ratio, targets } = readTelemetryConfig(options);
  return {
    mode,
    protocol: mode === "disabled" ? "none" : protocol,
    service,
    environment,
    release,
    ratio,
    signals: Object.keys(targets),
  };
}
