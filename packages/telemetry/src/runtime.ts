import {
  context,
  metrics,
  ROOT_CONTEXT,
  SpanKind,
  SpanStatusCode,
  TraceFlags,
  trace as apiTrace,
  type Attributes,
  type Span,
} from "@opentelemetry/api";
import { SeverityNumber } from "@opentelemetry/api-logs";
import { AsyncLocalStorageContextManager } from "@opentelemetry/context-async-hooks";
import { parseTraceParent } from "@opentelemetry/core";
import { resourceFromAttributes } from "@opentelemetry/resources";
import { LoggerProvider } from "@opentelemetry/sdk-logs";
import { MeterProvider } from "@opentelemetry/sdk-metrics";
import {
  ParentBasedSampler,
  RandomIdGenerator,
  SamplingDecision,
  TraceIdRatioBasedSampler,
  TracerProvider,
} from "@opentelemetry/sdk-trace";
import { createServerLogger } from "@bc-solutions-coder/logger/server";
import { createDelivery } from "./bounded-export.js";
import {
  disabledTelemetry,
  readTelemetryConfig,
  type TelemetryConfig,
  type TelemetryOptions,
} from "./configuration.js";
import { monitorCrashes } from "./crash.js";
import { logProcessor, metricReader, metricView, traceProcessor } from "./exporter.js";
import { LIMITS, HTTP_BUCKETS } from "./limits.js";
import type { TelemetryLogger } from "./logger-types.js";
import {
  eventName,
  httpMethod,
  routeTemplate,
  sanitizeAttributes,
  sanitizeException,
} from "./privacy.js";
import { fetchWithContext } from "./propagation.js";

const SCOPE = "wallow.telemetry";
const SERVER_ERROR = 500;
const samplingIds = new RandomIdGenerator();
const MS_PER_SECOND = 1000;
const severity = {
  debug: SeverityNumber.DEBUG,
  info: SeverityNumber.INFO,
  warn: SeverityNumber.WARN,
  error: SeverityNumber.ERROR,
};

export interface RequestOptions {
  /** Matched route template only. Omit when unmatched. */
  route?: string;
  /** Trusted peers control sampling. Browser peers supply correlation only. Defaults to none. */
  parent?: "trusted" | "browser" | "none";
}

function incoming(
  request: Request,
  policy: RequestOptions["parent"],
  root: TraceIdRatioBasedSampler,
) {
  if (policy !== "browser" && policy !== "trusted") {
    return ROOT_CONTEXT;
  }
  const header = request.headers.get("traceparent");
  const parsed = header && parseTraceParent(header);
  if (!parsed || !/^00-.*-0[01]$/u.test(header)) {
    return ROOT_CONTEXT;
  }
  if (policy === "browser") {
    // A caller can choose its own ID. Decide locally using independent randomness.
    parsed.traceFlags =
      root.shouldSample(ROOT_CONTEXT, samplingIds.generateTraceId()).decision ===
      SamplingDecision.RECORD_AND_SAMPLED
        ? TraceFlags.SAMPLED
        : TraceFlags.NONE;
  }
  return apiTrace.setSpanContext(ROOT_CONTEXT, { ...parsed, isRemote: true });
}

function configure(options: TelemetryOptions) {
  try {
    return readTelemetryConfig(options);
  } catch (error) {
    if (options.strict) {
      throw error;
    }
    console.warn("Invalid OpenTelemetry settings. Export disabled.");
    return disabledTelemetry(options.serviceName);
  }
}

function start(config: TelemetryConfig, onStopped: () => void) {
  const resource = resourceFromAttributes({
    "service.name": config.service,
    "service.namespace": config.namespace,
    "service.version": config.release,
    "service.instance.id": config.instance,
    "deployment.environment.name": config.environment,
  });
  const delivery = createDelivery(config);
  const captured = new WeakSet<object>();
  const delivered = new WeakSet<object>();
  let capturing: WeakRef<object> | undefined;
  const root = new TraceIdRatioBasedSampler(config.ratio);
  const traces =
    config.targets.traces &&
    new TracerProvider({
      resource,
      sampler: new ParentBasedSampler({ root }),
      spanProcessors: [traceProcessor(delivery)],
      spanLimits: {
        attributeCountLimit: LIMITS.attributes,
        attributeValueLengthLimit: LIMITS.valueBytes,
        eventCountLimit: LIMITS.events,
        linkCountLimit: LIMITS.links,
        attributePerEventCountLimit: LIMITS.attributes,
        attributePerLinkCountLimit: LIMITS.attributes,
      },
    });
  const logs =
    config.targets.logs &&
    new LoggerProvider({
      resource,
      processors: [
        logProcessor(delivery, () => {
          const ref = capturing;
          if (!ref) {
            return;
          }
          return () => {
            const error = ref.deref();
            if (error) {
              delivered.add(error);
            }
          };
        }),
      ],
      logRecordLimits: {
        attributeCountLimit: LIMITS.attributes,
        attributeValueLengthLimit: LIMITS.valueBytes,
      },
    });
  const meters =
    config.targets.metrics &&
    new MeterProvider({ resource, views: [metricView], readers: [metricReader(delivery)] });
  const manager = traces && new AsyncLocalStorageContextManager();
  const ownsContext = manager && context.setGlobalContextManager(manager);
  if (ownsContext) {
    manager.enable();
  }
  const ownsTraces = traces && apiTrace.setGlobalTracerProvider(traces);
  const ownsMetrics = meters && metrics.setGlobalMeterProvider(meters);
  const tracer = traces?.getTracer(SCOPE);
  const bridge = logs?.getLogger(SCOPE);
  const duration = meters?.getMeter(SCOPE).createHistogram("http.server.request.duration", {
    unit: "s",
    advice: { explicitBucketBoundaries: HTTP_BUCKETS },
  });
  const stopMonitoring =
    config.targets.logs && monitorCrashes(config.targets.logs, resource, delivered);

  let stopping: Promise<void> | undefined;
  const core = createServerLogger({
    service: config.service,
    level: "debug",
    console: !bridge,
    sink(records) {
      if (!bridge || stopping) {
        return;
      }
      for (const record of records) {
        bridge.emit({
          body: record.event,
          severityText: record.level.toUpperCase(),
          severityNumber: severity[record.level],
          attributes: sanitizeAttributes(record.attrs),
        });
      }
    },
  });
  function logger(base: Record<string, unknown>): TelemetryLogger {
    function emit(
      level: "debug" | "info" | "warn" | "error",
      event: string,
      attrs?: Record<string, unknown>,
      error?: unknown,
    ): void {
      try {
        if (!eventName(event, "")) {
          return;
        }
        const values = sanitizeAttributes({ ...base, ...attrs });
        // Error objects never enter the logger's unsanitized exception serializer.
        core[level](event, { ...values, ...(error === undefined ? {} : sanitizeException(error)) });
      } catch {
        /* Telemetry cannot interrupt application work. */
      }
    }
    return {
      debug: (event, attrs, error) => emit("debug", event, attrs, error),
      info: (event, attrs, error) => emit("info", event, attrs, error),
      warn: (event, attrs, error) => emit("warn", event, attrs, error),
      error: (event, attrs, error) => emit("error", event, attrs, error),
      child: (attrs) => logger({ ...base, ...attrs }),
    };
  }
  const log = logger({});
  function captureException(error: unknown, expected = false) {
    if (typeof error === "object" && error !== null) {
      if (captured.has(error)) {
        return;
      }
      captured.add(error);
      capturing = new WeakRef(error);
    }
    try {
      if (expected) {
        log.warn("exception.handled", {}, error);
      } else {
        log.error("exception.unexpected", {}, error);
      }
    } finally {
      capturing = undefined;
    }
  }

  async function trace<T>(name: string, operation: () => T | Promise<T>): Promise<T> {
    if (stopping || config.mode === "disabled") {
      return await operation();
    }
    async function run(span?: Span): Promise<T> {
      try {
        return await operation();
      } catch (error) {
        span?.setStatus({ code: SpanStatusCode.ERROR });
        captureException(error);
        throw error;
      } finally {
        span?.end();
      }
    }
    return tracer
      ? tracer.startActiveSpan(
          eventName(name, "application.operation"),
          { kind: SpanKind.INTERNAL },
          run,
        )
      : run();
  }

  function instrument(
    handler: (request: Request) => Response | Promise<Response>,
    options: RequestOptions,
  ) {
    const route = routeTemplate(options.route);
    return async (request: Request): Promise<Response> => {
      if (stopping || config.mode === "disabled") {
        return await handler(request);
      }
      const method = httpMethod(request.method);
      const attributes: Attributes = {
        "http.request.method": method,
        "url.scheme": new URL(request.url).protocol === "https:" ? "https" : "http",
      };
      if (route) {
        attributes["http.route"] = route;
      }
      async function run(span?: Span) {
        const startTime = performance.now();
        try {
          const response = await handler(request);
          attributes["http.response.status_code"] = response.status;
          if (response.status >= SERVER_ERROR) {
            span?.setStatus({ code: SpanStatusCode.ERROR });
            attributes["error.type"] = String(response.status);
            log.error("request.failed", attributes);
          }
          return response;
        } catch (error) {
          if (!request.signal.aborted) {
            span?.setStatus({ code: SpanStatusCode.ERROR });
            attributes["error.type"] = sanitizeException(error)["exception.type"] ?? "Error";
            captureException(error);
          }
          throw error;
        } finally {
          duration?.record((performance.now() - startTime) / MS_PER_SECOND, attributes);
          span?.setAttributes(attributes);
          span?.end();
        }
      }
      return tracer
        ? tracer.startActiveSpan(
            route ? `${method} ${route}` : method,
            { kind: SpanKind.SERVER, attributes },
            incoming(request, options.parent, root),
            run,
          )
        : run();
    };
  }
  const outbound: typeof fetch = async (input, init) => {
    const request = new Request(input, init);
    const body = init?.body;
    return await fetchWithContext(
      request,
      config.ownedOrigins,
      stopping ? undefined : tracer,
      undefined,
      typeof body === "string" || body instanceof URLSearchParams || body instanceof Blob
        ? body
        : undefined,
    );
  };

  async function drain() {
    stopMonitoring?.();
    let timer: NodeJS.Timeout | undefined;
    try {
      // Start the common deadline before the SDKs begin serializing their final batches.
      const deadline = new Promise<void>((resolve) => {
        timer = setTimeout(resolve, LIMITS.exportMs);
      });
      await Promise.race([
        deadline,
        Promise.allSettled([traces?.shutdown(), logs?.shutdown(), meters?.shutdown()]),
      ]);
    } finally {
      clearTimeout(timer);
      delivery.abort();
      if (ownsTraces) {
        apiTrace.disable();
      }
      if (ownsMetrics) {
        metrics.disable();
      }
      if (ownsContext) {
        context.disable();
      }
      onStopped();
    }
  }
  return {
    mode: config.mode,
    logger: log,
    captureException,
    trace,
    instrument,
    fetch: outbound,
    stats: delivery.stats,
    async flush() {
      if (stopping) {
        return stopping;
      }
      await Promise.allSettled([traces?.forceFlush(), logs?.forceFlush(), meters?.forceFlush()]);
    },
    shutdown() {
      stopping ??= drain();
      return stopping;
    },
  };
}

function compare({ instance: _instance, ownedOrigins, ...settings }: TelemetryConfig) {
  return JSON.stringify({ ...settings, ownedOrigins: [...ownedOrigins] });
}

let active: { config: TelemetryConfig; handle: ReturnType<typeof start> } | undefined;

/** Initialize explicitly after loading server configuration. Imports create no
 * hooks, exporters or network traffic. A process has one active destination. */
export function initializeTelemetry(options: TelemetryOptions = {}) {
  const config = configure(options);
  const disabled = () => start(disabledTelemetry(config.service), () => {});
  if (config.mode === "disabled") {
    return disabled();
  }
  if (active) {
    if (compare(active.config) === compare(config)) {
      return active.handle;
    }
    if (options.strict) {
      throw new Error("OpenTelemetry is already configured");
    }
    console.warn("OpenTelemetry is already configured. Additional exporter disabled.");
    return disabled();
  }
  const handle = start(config, () => {
    active = undefined;
  });
  active = { config, handle };
  console.info("OpenTelemetry", {
    mode: config.mode,
    protocol: "http/protobuf",
    service: config.service,
    environment: config.environment,
    release: config.release,
    ratio: config.ratio,
  });
  return handle;
}
