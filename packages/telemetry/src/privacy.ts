import { LIMITS } from "./limits.js";

const START = 0;
const FIRST_FRAME = 1;
const privateKey =
  /(?:name|email|ip(?:address)?|body|form|cookie|token|secret|password|authorization|baggage|session|user|organization|credential|sql|statement|header|path|url|query|exception.message|request.id)/iu;
const eventKey = /^[a-z][a-z\d_.-]{0,127}$/u;
const keyPattern = /^[A-Za-z][A-Za-z0-9_.-]{0,127}$/u;
const errorClass = /^(?:Type|Range|Syntax|Reference|URI|Eval|Abort|Timeout|Network)?Error$/u;
const method = /^(?:GET|POST|PUT|PATCH|HEAD|OPTIONS|CONNECT|TRACE|DELETE)$/u;
const code = /^[a-zA-Z0-9_-][\w.-]{0,63}$/u;
const ip = /\b(?:\d{1,3}\.){3}\d{1,3}\b/u;
const safeLocation = /^[\w.-]+\.(?:jsx?|tsx?|mjs|cjs):\d+:\d+$/u;
const numeric = /^(?:\d{1,10})(?:\.\d+)?$/u;
const timeKey =
  /(?:duration|timing|size|start|end|time|count|delay|stalled|blocked|transfer|value|bytes)/iu;
const outcome =
  /^(?:success|failure|accepted|rejected|error|cancelled|hit|miss|ok|retry|timeout|unknown)$/u;

export function eventName(value: unknown, fallback: string): string {
  return typeof value === "string" && eventKey.test(value) && !ip.test(value) ? value : fallback;
}
export function httpMethod(value: string) {
  return method.test(value) ? value : "_OTHER";
}
/** Route templates are declared by the host. Never derive one from Request.url. */
export function routeTemplate(value: unknown): string | undefined {
  return typeof value === "string" && /^\/[\w./:*{}$-]{0,127}$/u.test(value) && !ip.test(value)
    ? value
    : undefined;
}

/** Page metadata must not include path, IP, credentials, query or fragment. */
export function sanitizeUrl(value: string): string {
  try {
    const url = new URL(value);
    return /^(?:http|https):$/u.test(url.protocol) &&
      !ip.test(url.hostname) &&
      !url.hostname.includes(":")
      ? url.origin
      : "[redacted]";
  } catch {
    return "[redacted]";
  }
}

type Primitive = number | string | boolean;
function safeValue(key: string, value: unknown): Primitive | undefined {
  if (key === "http.route") {
    return routeTemplate(value);
  }
  if (key === "url.scheme") {
    return value === "http" || value === "https" ? value : undefined;
  }
  if (key === "http.request.method") {
    return typeof value === "string" ? httpMethod(value) : undefined;
  }
  if (privateKey.test(key) || /^(?:service|deployment|wallow)[._]/u.test(key)) {
    return "[redacted]";
  }
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : undefined;
  }
  if (typeof value === "boolean") {
    return value;
  }
  if (typeof value !== "string" || value.length > LIMITS.valueBytes || ip.test(value)) {
    return undefined;
  }
  if (key === "exception.stacktrace") {
    return value
      .split("\n")
      .filter((frame) => safeLocation.test(frame))
      .slice(START, LIMITS.stackFrames)
      .join("\n");
  }
  if (key === "exception.type" || key === "error.type") {
    return errorClass.test(value) || /^\d{3}$/u.test(value) ? value : "Error";
  }
  if (key === "source" && /^(?:browser|server|worker)$/u.test(value)) {
    return value;
  }
  if (key === "outcome" && outcome.test(value)) {
    return value;
  }
  if (timeKey.test(key) && numeric.test(value)) {
    return value;
  }
  return undefined;
}

/** Keep typed counters and bounded technical fields. Nested and free-form input is discarded. */
export function sanitizeAttributes(input: unknown): Record<string, Primitive> {
  const result: Record<string, Primitive> = {};
  if (!input || typeof input !== "object" || Array.isArray(input)) {
    return result;
  }
  for (const [key, item] of Object.entries(input).slice(START, LIMITS.attributes)) {
    const safe = keyPattern.test(key) && !ip.test(key) ? safeValue(key, item) : undefined;
    if (safe !== undefined) {
      result[key] = safe;
    }
  }
  return result;
}

export function scopeName(name: string): string {
  return code.test(name) && !ip.test(name) ? name : "application";
}

/** Exception messages may contain personal content. Keep only bounded code locations. */
export function sanitizeException(error: unknown): Record<string, string> {
  if (!(error instanceof Error)) {
    return { "exception.type": "Error" };
  }
  const frames = (error.stack ?? "")
    .split("\n")
    .slice(FIRST_FRAME, FIRST_FRAME + LIMITS.stackFrames)
    .flatMap((line) => {
      const location = /(?:\/|\\)(?<location>[\w.-]+:\d+:\d+)\)?$/u.exec(line.trim())?.groups
        ?.location;
      return location && safeLocation.test(location) ? [location] : [];
    });
  return {
    "exception.type": errorClass.test(error.name) ? error.name : "Error",
    "exception.stacktrace": frames.join("\n").slice(START, LIMITS.valueBytes),
  };
}
