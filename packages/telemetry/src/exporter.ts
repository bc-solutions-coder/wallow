import { SpanKind, TraceFlags, type Attributes, type SpanContext } from "@opentelemetry/api";
import { ExportResultCode, type ExportResult } from "@opentelemetry/core";
import {
  ProtobufLogsSerializer,
  ProtobufMetricsSerializer,
  ProtobufTraceSerializer,
} from "@opentelemetry/otlp-transformer";
import {
  BatchLogRecordProcessor,
  type LogRecordProcessor,
  type ReadableLogRecord,
} from "@opentelemetry/sdk-logs";
import {
  BatchSpanProcessor,
  type ReadableSpan,
  type SpanProcessor,
} from "@opentelemetry/sdk-trace";
import {
  AggregationTemporality,
  PeriodicExportingMetricReader,
  type MetricData,
  type ResourceMetrics,
  type ScopeMetrics,
  type ViewOptions,
} from "@opentelemetry/sdk-metrics";
import { type Delivery } from "./bounded-export.js";
import { LIMITS } from "./limits.js";
import { eventName, httpMethod, sanitizeAttributes, scopeName } from "./privacy.js";

export type { ExportStats } from "./bounded-export.js";
const ZERO = 0;
const ONE = 1;
const HALF = 2;
type Serialize<T> = (items: T[]) => Uint8Array | undefined;
type Done = (result: ExportResult) => void;

function interval() {
  return LIMITS.exportMs - Math.floor(Math.random() * LIMITS.jitterMs);
}

function lifecycle() {
  // Automatic SDK batches may already have left the processor when forceFlush starts.
  const active = new Set<Promise<void>>();
  const drain = async () => {
    await Promise.allSettled(active);
  };
  return {
    forceFlush: drain,
    shutdown: drain,
    track(work: Promise<void>, done: Done) {
      active.add(work);
      void work
        .then(
          () => {
            done({ code: ExportResultCode.SUCCESS });
          },
          () => {
            done({ code: ExportResultCode.FAILED });
          },
        )
        .finally(() => {
          active.delete(work);
        });
    },
  };
}

/** Gate the SDK queue by encoded size, including items already being exported. */
function batches<T extends object>(
  delivery: Delivery,
  signal: "logs" | "traces",
  serialize: Serialize<T>,
) {
  const lifecycleHooks = lifecycle();
  async function transmit(items: T[]) {
    let group: T[] = [];
    let bytes = ZERO;
    async function send() {
      const body = serialize(group);
      if (!body) {
        delivery.drop(signal, "oversized", group.length);
        return;
      }
      if (await delivery.send(signal, body, group.length, group)) {
        // Partial success carries no identity. Confirm individual records only for full success.
        for (const item of group) {
          delivery.ticket(item)?.accepted?.();
        }
      }
    }
    try {
      for (const item of items) {
        const ticket = delivery.ticket(item);
        if (ticket && performance.now() - ticket.at > LIMITS.ageMs) {
          delivery.drop(signal, "expired");
          delivery.release(item);
        } else if (ticket) {
          if (bytes + ticket.size > LIMITS.requestBytes) {
            // eslint-disable-next-line no-await-in-loop -- send sequentially at complete-record boundaries
            await send();
            bytes = ZERO;
            group = [];
          }
          bytes += ticket.size;
          group.push(item);
        }
      }
      if (group.length > ZERO) {
        await send();
      }
    } finally {
      for (const item of items) {
        delivery.release(item);
      }
    }
  }
  return {
    admit(item: T, accepted?: () => void) {
      try {
        return delivery.reserve(signal, item, serialize([item])?.byteLength ?? ZERO, ONE, accepted);
      } catch {
        delivery.drop(signal, "oversized");
        return false;
      }
    },
    options: {
      scheduledDelayMillis: interval(),
      maxExportBatchSize: LIMITS.recordsPerBatch,
      exportTimeoutMillis: LIMITS.exportMs,
      maxQueueSize: LIMITS.maxRecords,
      exporter: {
        ...lifecycleHooks,
        export(items: T[], done: Done) {
          lifecycleHooks.track(transmit(items), done);
        },
      },
    },
  };
}

function identifiers(value: SpanContext): SpanContext {
  const { traceId, spanId, traceFlags, isRemote } = value;
  return { traceId, spanId, traceFlags, isRemote };
}

/** Snapshot only SDK export fields. Never retain a mutable span, its arbitrary
 * status message, tracestate, URL or exception message in the batch. */
const safeScopes = new WeakMap<object, { name: string }>();
function safeScope(scope: ReadableSpan["instrumentationScope"]) {
  let safe = safeScopes.get(scope);
  if (!safe) {
    safe = { name: scopeName(scope.name) };
    safeScopes.set(scope, safe);
  }
  return safe;
}

function safeSpan(span: ReadableSpan): ReadableSpan {
  const attributes = sanitizeAttributes(span.attributes);
  const method = httpMethod(String(attributes["http.request.method"]));
  const route = attributes["http.route"];
  let name = eventName(span.name, "application.operation");
  if (span.kind === SpanKind.SERVER || span.kind === SpanKind.CLIENT) {
    name = route ? `${method} ${route}` : method;
  }
  const ids = identifiers(span.spanContext());
  return {
    name,
    kind: span.kind,
    attributes,
    spanContext: () => ids,
    parentSpanContext: span.parentSpanContext && identifiers(span.parentSpanContext),
    resource: span.resource,
    instrumentationScope: safeScope(span.instrumentationScope),
    startTime: span.startTime,
    endTime: span.endTime,
    duration: span.duration,
    ended: true,
    status: { code: span.status.code },
    events: span.events.map((event) => ({
      name: eventName(event.name, "event"),
      time: event.time,
      attributes: sanitizeAttributes(event.attributes),
    })),
    links: span.links.map((link) => ({
      context: identifiers(link.context),
      attributes: sanitizeAttributes(link.attributes),
    })),
    droppedEventsCount: span.droppedEventsCount,
    droppedLinksCount: span.droppedLinksCount,
    droppedAttributesCount: span.droppedAttributesCount,
  };
}

export function traceProcessor(delivery: Delivery): SpanProcessor {
  const gate = batches<ReadableSpan>(delivery, "traces", ProtobufTraceSerializer.serializeRequest);
  const processor = new BatchSpanProcessor(gate.options);
  return {
    onStart: (span, parent) => processor.onStart(span, parent),
    onEnd(span) {
      if (!(span.spanContext().traceFlags & TraceFlags.SAMPLED)) {
        return;
      }
      const record = safeSpan(span);
      if (gate.admit(record)) {
        processor.onEnd(record);
      }
    },
    forceFlush: async () => {
      await processor.forceFlush();
      await gate.options.exporter.forceFlush();
    },
    shutdown: () => processor.shutdown(),
  };
}

export function logProcessor(
  delivery: Delivery,
  confirmation: () => undefined | (() => void),
): LogRecordProcessor {
  const gate = batches<ReadableLogRecord>(
    delivery,
    "logs",
    ProtobufLogsSerializer.serializeRequest,
  );
  const processor = new BatchLogRecordProcessor(gate.options);
  return {
    onEmit(record) {
      // Only the private, sanitized host logger can reach this provider.
      if (gate.admit(record, confirmation())) {
        processor.onEmit(record);
      }
    },
    forceFlush: () => processor.forceFlush(),
    shutdown: () => processor.shutdown(),
  };
}

const metricKeys = new Set([
  "http.request.method",
  "http.route",
  "url.scheme",
  "http.response.status_code",
  "error.type",
  "outcome",
]);
function dimensions(values: Attributes): Attributes {
  return Object.fromEntries(
    Object.entries(sanitizeAttributes(values)).filter(([key]) => metricKeys.has(key)),
  );
}
export const metricView: ViewOptions = {
  instrumentName: "*",
  aggregationCardinalityLimit: LIMITS.metricCardinality,
  attributesProcessors: [{ process: dimensions }],
};

function metricScopes(data: ResourceMetrics): ScopeMetrics[] {
  return data.scopeMetrics.map(({ scope, metrics }) => ({
    scope: { name: scopeName(scope.name) },
    metrics: metrics.map((metric) => ({
      ...metric,
      descriptor: {
        ...metric.descriptor,
        name: scopeName(metric.descriptor.name),
        description: "",
        unit: /^[a-zA-Z0-9{}%./_-]{0,32}$/u.test(metric.descriptor.unit)
          ? metric.descriptor.unit
          : "",
      },
    })),
  }));
}

function pointCount(scopes: ScopeMetrics[]) {
  let count = ZERO;
  for (const scope of scopes) {
    for (const metric of scope.metrics) {
      count += metric.dataPoints.length;
    }
  }
  return count;
}

function subset(scopes: ScopeMetrics[], start: number, end: number): ScopeMetrics[] {
  let offset = ZERO;
  return scopes.flatMap(({ scope, metrics }) => {
    const included: MetricData[] = [];
    for (const metric of metrics) {
      const from = Math.max(ZERO, start - offset);
      const to = Math.min(metric.dataPoints.length, end - offset);
      if (to > from) {
        included.push({ ...metric, dataPoints: metric.dataPoints.slice(from, to) } as MetricData);
      }
      offset += metric.dataPoints.length;
    }
    return included.length > ZERO ? [{ scope, metrics: included }] : [];
  });
}

export function metricReader(delivery: Delivery) {
  const lifecycleHooks = lifecycle();
  async function transmit(data: ResourceMetrics): Promise<void> {
    const count = pointCount(data.scopeMetrics);
    if (count === ZERO) {
      return;
    }
    const body = ProtobufMetricsSerializer.serializeRequest(data);
    if (body && body.byteLength > LIMITS.requestBytes && count > ONE) {
      // Preserve resource, instrument, temporality and whole histogram points.
      const middle = Math.floor(count / HALF);
      await transmit({ ...data, scopeMetrics: subset(data.scopeMetrics, ZERO, middle) });
      await transmit({ ...data, scopeMetrics: subset(data.scopeMetrics, middle, count) });
      return;
    }
    if (!body || !delivery.reserve("metrics", data, body.byteLength, count)) {
      return;
    }
    try {
      await delivery.send("metrics", body, count, [data]);
    } finally {
      delivery.release(data);
    }
  }
  return new PeriodicExportingMetricReader({
    exportIntervalMillis: interval(),
    maxExportBatchSize: LIMITS.pointsPerBatch,
    cardinalityLimits: { default: LIMITS.metricCardinality },
    exporter: {
      ...lifecycleHooks,
      selectAggregationTemporality: () => AggregationTemporality.CUMULATIVE,
      export(data, done) {
        lifecycleHooks.track(
          transmit({ resource: data.resource, scopeMetrics: metricScopes(data) }),
          done,
        );
      },
    },
  });
}
