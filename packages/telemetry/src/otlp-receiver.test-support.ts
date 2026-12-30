import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { once } from "node:events";
import { createServer } from "node:http";
import { constants as http } from "node:http2";
import { join } from "node:path";
import { buffer } from "node:stream/consumers";
import { fileURLToPath } from "node:url";
import protobuf from "protobufjs";
import fixture from "../../../tests/observability/cases.json" with { type: "json" };

export const trial = fixture;

export async function mountedHeaders() {
  const folder = await mkdtemp(join(tmpdir(), "wallow-otel-"));
  const path = join(folder, "headers.json");
  return {
    path,
    write: (headers: Record<string, string>) => writeFile(path, JSON.stringify(headers)),
    close: () => rm(folder, { force: true, recursive: true }),
  };
}

const root = new protobuf.Root();
const folder = fileURLToPath(new URL("../../../tests/observability/otlp/", import.meta.url));
root.resolvePath = (_, path) => join(folder, path);
const FIRST = 0;
const LAST = -1;
const SINGLE = 1;
const EPHEMERAL_PORT = 0;
const signals = { traces: "trace", metrics: "metrics", logs: "logs" };
root.loadSync(
  Object.values(signals).map((s) => `opentelemetry/proto/collector/${s}/v1/${s}_service.proto`),
);
const namespace = "opentelemetry.proto.collector.";

type Signal = keyof typeof signals;
export interface Receipt {
  signal: Signal;
  path: string;
  contentType: string;
  encoding: string | undefined;
  instance: string | undefined;
  bytes: number;
  at: number;
  body: unknown;
}

function message(signal: Signal, direction: "Request" | "Response") {
  const name = signals[signal];
  const service = name[FIRST]?.toUpperCase() + name.slice(SINGLE);
  return root.lookupType(`${namespace + name}.v1.Export${service}Service${direction}`);
}

function decode(signal: Signal, payload: Buffer) {
  const type = message(signal, "Request");
  return type.toObject(type.decode(payload), { longs: String, bytes: String });
}

/** Loopback only. Keep the test instance marker but never record inbound credentials. */
export async function receiveOtlp(reply: "ok" | "partial" | "throttle" | "stall" = "ok") {
  const posts: Receipt[] = [];
  const errors: unknown[] = [];
  const aborted: Signal[] = [];
  const throttled = new Set<Signal>();
  const server = createServer(async (request, response) => {
    try {
      const path = request.url ?? "";
      const signal = path.split("/").at(LAST);
      if (
        request.method !== "POST" ||
        (signal !== "traces" && signal !== "metrics" && signal !== "logs")
      ) {
        response.writeHead(http.HTTP_STATUS_NOT_FOUND).end();
        return;
      }
      const payload = await buffer(request);
      const contentType = request.headers["content-type"]?.split(";")[FIRST] ?? "";
      const json = contentType === "application/json";
      posts.push({
        signal,
        path,
        contentType,
        at: performance.now(),
        bytes: payload.length,
        instance: request.headersDistinct["x-trial-instance"]?.[FIRST],
        encoding: request.headers["content-encoding"],
        body: json ? JSON.parse(payload.toString("utf8")) : decode(signal, payload),
      });
      if (reply === "stall") {
        response.once("close", () => aborted.push(signal));
        return;
      }
      if (reply === "throttle" && !throttled.has(signal)) {
        throttled.add(signal);
        response
          .writeHead(http.HTTP_STATUS_TOO_MANY_REQUESTS, {
            "retry-after": String(trial.retryAfterSeconds),
          })
          .end();
        return;
      }
      const result = reply === "partial" ? trial.partial[signal] : {};
      const responseType = message(signal, "Response");
      response.writeHead(http.HTTP_STATUS_OK, { "content-type": contentType });
      response.end(
        json
          ? JSON.stringify(result)
          : responseType.encode(responseType.fromObject(result)).finish(),
      );
    } catch (error) {
      errors.push(error);
      response.writeHead(http.HTTP_STATUS_BAD_REQUEST).end();
    }
  });
  server.listen(EPHEMERAL_PORT, "127.0.0.1");
  await once(server, "listening");
  const address = server.address();
  if (!address || typeof address === "string") {
    throw new Error("Missing test listener");
  }
  return {
    url: `http://127.0.0.1:${address.port}`,
    posts,
    aborted,
    async close() {
      server.close();
      server.closeAllConnections();
      await once(server, "close");
      if (errors.length > FIRST) {
        throw new AggregateError(errors, "OTLP decoding failed");
      }
    },
  };
}
