import { constants as http } from "node:http2";
import { setTimeout as delay } from "node:timers/promises";
import { context } from "@opentelemetry/api";
import { suppressTracing } from "@opentelemetry/core";
import {
  ProtobufLogsSerializer,
  ProtobufMetricsSerializer,
  ProtobufTraceSerializer,
} from "@opentelemetry/otlp-transformer";
import { type Signal, type ExportTarget, type TelemetryConfig } from "./configuration.js";
import { LIMITS } from "./limits.js";

export interface ExportStats {
  queuedBytes: number;
  exported: number;
  dropped: number;
  failed: number;
}

interface SignalStats {
  configured: boolean;
  attempted: number;
  accepted: number;
  rejected: number;
  warnings: number;
  retries: number;
  dropped: number;
  overflow: number;
  oversized: number;
  expired: number;
  unknown: number;
  permanent: number;
  exhausted: number;
  queued: number;
}

export interface ServerExportStats extends ExportStats {
  oldestAgeMs: number;
  signals: Record<Signal, SignalStats>;
}

type Reason = "overflow" | "oversized" | "expired" | "permanent" | "exhausted";
interface Reservation {
  size: number;
  at: number;
  signal: Signal;
  count: number;
  accepted?: () => void;
  state?: "pending" | "sending" | "settled";
}

const EMPTY = 0;
const ONE = 1;
const DOUBLE = 2;
const OK = 200;
const RETRYABLE = new Set<number>([
  http.HTTP_STATUS_TOO_MANY_REQUESTS,
  http.HTTP_STATUS_BAD_GATEWAY,
  http.HTTP_STATUS_SERVICE_UNAVAILABLE,
  http.HTTP_STATUS_GATEWAY_TIMEOUT,
]);
const SECOND = 1000;
const BASE_DELAY_MS = 150;
const PROTOBUF = "application/x-protobuf";

function counters(target?: ExportTarget): SignalStats {
  return {
    configured: target !== undefined,
    attempted: 0,
    accepted: 0,
    rejected: 0,
    warnings: 0,
    retries: 0,
    dropped: 0,
    overflow: 0,
    oversized: 0,
    expired: 0,
    unknown: 0,
    permanent: 0,
    exhausted: 0,
    queued: 0,
  };
}

function decode(signal: Signal, bytes: Buffer) {
  // An OTLP success is empty or has the known partial_success field. The
  // upstream codec skips unknown fields, including truncated fixed-width data.
  function result(partial: { errorMessage?: string } | undefined, rejected = EMPTY) {
    if (bytes.length > EMPTY && !partial) {
      throw new Error("Unrecognized OTLP acknowledgement");
    }
    return { rejected, warning: Boolean(partial?.errorMessage) };
  }
  switch (signal) {
    case "logs": {
      const partial = ProtobufLogsSerializer.deserializeResponse(bytes).partialSuccess;
      return result(partial, partial?.rejectedLogRecords);
    }
    case "metrics": {
      const partial = ProtobufMetricsSerializer.deserializeResponse(bytes).partialSuccess;
      return result(partial, partial?.rejectedDataPoints);
    }
    case "traces": {
      const partial = ProtobufTraceSerializer.deserializeResponse(bytes).partialSuccess;
      return result(partial, partial?.rejectedSpans);
    }
    default: {
      throw new Error("Invalid OTLP signal");
    }
  }
}

async function responseBytes(response: Response) {
  const chunks: Uint8Array[] = [];
  let size = EMPTY;
  const reader = response.body?.getReader();
  if (reader) {
    try {
      while (true) {
        // eslint-disable-next-line no-await-in-loop -- Enforce the limit before accumulating more chunks.
        const item = await reader.read();
        if (item.done) {
          break;
        }
        size += item.value.byteLength;
        if (size > LIMITS.acknowledgementBytes) {
          void reader.cancel().catch(() => {});
          throw new Error("Oversized OTLP acknowledgement");
        }
        chunks.push(item.value);
      }
    } finally {
      reader.releaseLock();
    }
  }
  return Buffer.concat(chunks, size);
}

function retryDelay(header: string | null, attempt: number) {
  if (header && /^\d+$/u.test(header)) {
    return Number(header) * SECOND;
  }
  if (header && Number.isFinite(Date.parse(header))) {
    return Math.max(EMPTY, Date.parse(header) - Date.now());
  }
  return BASE_DELAY_MS * DOUBLE ** attempt * (ONE + Math.random());
}

/** This is the only retry owner. A disconnect after a possible write is ambiguous. */
function safeToRetry(error: unknown) {
  const cause = error instanceof Error ? error.cause : undefined;
  return (
    typeof cause === "object" &&
    cause !== null &&
    "code" in cause &&
    ["ECONNREFUSED", "EAI_AGAIN", "UND_ERR_CONNECT_TIMEOUT", "ENETUNREACH"].includes(
      String(cause.code),
    )
  );
}

/**
 * The SDK batch processors and periodic reader own scheduling. Retain only a
 * byte reservation for each admitted record until its OTLP reply is consumed.
 * Upstream JS 0.303.0 has no shared byte admission or per-batch acceptance hook.
 */
export function createDelivery(config: TelemetryConfig) {
  const signals = {
    logs: counters(config.targets.logs),
    traces: counters(config.targets.traces),
    metrics: counters(config.targets.metrics),
  };
  const reserved = new Map<object, Reservation>();
  const stop = new AbortController();
  let queuedBytes = EMPTY;
  let exported = EMPTY;
  let dropped = EMPTY;
  let failed = EMPTY;

  function drop(signal: Signal, reason: Reason, count = ONE) {
    signals[signal][reason] += count;
    signals[signal].dropped += count;
    dropped += count;
  }
  function reserve(
    signal: Signal,
    record: object,
    size: number,
    count = ONE,
    accepted?: () => void,
  ) {
    if (stop.signal.aborted) {
      drop(signal, "expired", count);
      return false;
    }
    if (size < ONE || size > LIMITS.requestBytes) {
      drop(signal, "oversized", count);
      return false;
    }
    // A single-record protobuf includes its own resource, scope and field framing.
    // This upper-bounds its contribution to a batch. Charge the wire copy too.
    const charge = DOUBLE * size;
    if (
      queuedBytes + charge > LIMITS.bufferedBytes ||
      signals[signal].queued + count > LIMITS.maxRecords
    ) {
      drop(signal, "overflow", count);
      return false;
    }
    reserved.set(record, { signal, size, at: performance.now(), count, accepted });
    signals[signal].queued += count;
    queuedBytes += charge;
    return true;
  }
  function release(record: object) {
    const ticket = reserved.get(record);
    if (!ticket) {
      return;
    }
    reserved.delete(record);
    queuedBytes -= DOUBLE * ticket.size;
    signals[ticket.signal].queued -= ticket.count;
  }

  function mark(records: readonly object[], state: Reservation["state"]) {
    for (const record of records) {
      const ticket = reserved.get(record);
      if (ticket) {
        ticket.state = state;
      }
    }
  }

  async function send(
    signal: Signal,
    body: Uint8Array,
    count: number,
    records: readonly object[] = [],
  ) {
    try {
      return await transmit(signal, body, count, records);
    } finally {
      mark(records, "settled");
    }
  }

  async function transmit(
    signal: Signal,
    body: Uint8Array,
    count: number,
    records: readonly object[],
  ) {
    const target = config.targets[signal];
    const stats = signals[signal];
    if (stop.signal.aborted) {
      return false;
    }
    if (!target) {
      drop(signal, "expired", count);
      return false;
    }
    if (body.byteLength > LIMITS.requestBytes) {
      drop(signal, "oversized", count);
      return false;
    }
    const deadline = performance.now() + LIMITS.exportMs;
    const abort = AbortSignal.any([stop.signal, AbortSignal.timeout(LIMITS.exportMs)]);
    for (let attempt = EMPTY; attempt < LIMITS.attempts; attempt += ONE) {
      if (abort.aborted) {
        drop(signal, "expired", count);
        return false;
      }
      mark(records, "sending");
      stats.attempted += ONE;
      if (attempt > EMPTY) {
        stats.retries += ONE;
      }
      let retryAfter: string | null = null;
      let received = false;
      try {
        // eslint-disable-next-line no-await-in-loop -- One request in flight for this retry sequence.
        const response = await context.with(suppressTracing(context.active()), () =>
          fetch(target.url, {
            method: "POST",
            headers: { ...target.headers, "content-type": PROTOBUF, accept: PROTOBUF },
            redirect: "manual",
            body: Uint8Array.from(body),
            signal: abort,
          }),
        );
        received = true;
        if (response.status === OK) {
          // eslint-disable-next-line no-await-in-loop -- Read the bounded acknowledgement before deciding delivery.
          const data = await responseBytes(response);
          if (stop.signal.aborted) {
            return false;
          }
          const media = response.headers
            .get("content-type")
            ?.split(";")
            .at(EMPTY)
            ?.trim()
            .toLowerCase();
          if ((media && media !== PROTOBUF) || (!media && data.length > EMPTY)) {
            throw new Error("Wrong OTLP response format");
          }
          const { rejected, warning } = decode(signal, data);
          if (!Number.isSafeInteger(rejected) || rejected < EMPTY || rejected > count) {
            throw new Error("Invalid OTLP rejection count");
          }
          stats.accepted += count - rejected;
          stats.rejected += rejected;
          exported += count - rejected;
          if (warning && rejected === EMPTY) {
            stats.warnings += ONE;
          }
          return rejected === EMPTY;
        }
        failed += ONE;
        void response.body?.cancel().catch(() => {});
        if (!RETRYABLE.has(response.status)) {
          drop(signal, "permanent", count);
          return false;
        }
        retryAfter = response.headers.get("retry-after");
      } catch (error) {
        if (stop.signal.aborted) {
          return false;
        }
        failed += ONE;
        if (received || abort.aborted || !safeToRetry(error)) {
          stats.unknown += count;
          return false;
        }
      }
      mark(records, "pending");
      const wait = retryDelay(retryAfter, attempt);
      if (attempt + ONE >= LIMITS.attempts || wait >= deadline - performance.now()) {
        break;
      }
      try {
        // eslint-disable-next-line no-await-in-loop -- Retry-After and the original batch deadline both apply.
        await delay(wait, undefined, { signal: abort });
      } catch {
        if (!stop.signal.aborted) {
          drop(signal, "expired", count);
        }
        return false;
      }
    }
    drop(signal, "exhausted", count);
    return false;
  }

  return {
    reserve,
    release,
    drop,
    send,
    ticket: (record: object) => reserved.get(record),
    abort() {
      stop.abort();
      for (const [record, ticket] of reserved) {
        release(record);
        if (ticket.state === "sending") {
          signals[ticket.signal].unknown += ticket.count;
        } else if (ticket.state !== "settled") {
          drop(ticket.signal, "expired", ticket.count);
        }
      }
    },
    stats(): ServerExportStats {
      const oldest = reserved.values().next().value;
      return {
        queuedBytes,
        exported,
        dropped,
        failed,
        oldestAgeMs: oldest ? performance.now() - oldest.at : EMPTY,
        signals: structuredClone(signals),
      };
    },
  };
}
export type Delivery = ReturnType<typeof createDelivery>;
