import { spawnSync } from "node:child_process";
import { SeverityNumber } from "@opentelemetry/api-logs";
import { ProtobufLogsSerializer } from "@opentelemetry/otlp-transformer";
import { type Resource } from "@opentelemetry/resources";
import { LoggerProvider } from "@opentelemetry/sdk-logs";
import { type ExportTarget } from "./configuration.js";
import { LIMITS } from "./limits.js";
import { sanitizeException } from "./privacy.js";

/** Node exits immediately after this monitor. A synchronous processor has one
 * bounded attempt before exit, without interfering with the asynchronous queue. */
export function monitorCrashes(
  target: ExportTarget,
  resource: Resource,
  delivered: WeakSet<object>,
) {
  const provider = new LoggerProvider({
    resource,
    processors: [
      {
        async shutdown() {},
        async forceFlush() {},
        onEmit(record) {
          const bytes = ProtobufLogsSerializer.serializeRequest([record]);
          if (!bytes || bytes.byteLength > LIMITS.requestBytes) {
            return;
          }
          // Pass secrets through stdin, never command arguments or the child environment.
          spawnSync(
            process.execPath,
            [
              "--input-type=module",
              "-e",
              `
          let input = "";
          for await (const chunk of process.stdin) input += chunk;
          const {url,headers,payload} = JSON.parse(input);
          try {
            const response = await fetch(url, {
              method: "POST", redirect: "error", signal: AbortSignal.timeout(4000),
              headers: { ...headers,"content-type": "application/x-protobuf" },
              body: Buffer.from(payload,"base64"),
            });
            await response.body?.cancel();
          } catch {}
        `,
            ],
            {
              input: JSON.stringify({ ...target, payload: Buffer.from(bytes).toString("base64") }),
              timeout: LIMITS.exportMs,
              env: { NODE_EXTRA_CA_CERTS: process.env.NODE_EXTRA_CA_CERTS },
              stdio: ["pipe", "ignore", "ignore"],
            },
          );
        },
      },
    ],
  });
  const logger = provider.getLogger("wallow.telemetry");
  function monitor(error: Error) {
    if (delivered.has(error)) {
      return;
    }
    try {
      logger.emit({
        body: "exception.unexpected",
        severityText: "ERROR",
        severityNumber: SeverityNumber.ERROR,
        attributes: sanitizeException(error),
      });
    } catch {
      /* Preserve Node's existing uncaught-exception behavior. */
    }
  }
  process.on("uncaughtExceptionMonitor", monitor);
  return () => {
    process.removeListener("uncaughtExceptionMonitor", monitor);
    void provider.shutdown();
  };
}
