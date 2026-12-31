import { createBrowserRelay, type BrowserRelayOptions } from "./relay.js";
import { initializeTelemetry } from "./runtime.js";

interface BrowserRecord {
  level: "debug" | "info" | "warn" | "error";
  event: string;
}

interface HostOptions {
  serviceName: string;
  /** Fixed deployment addresses only. Never populate this list from Host. */
  ownedUrls: readonly (string | undefined)[];
  publicUrl?: string | undefined;
  resolveOrigin: (request: Request) => string;
  resolveSession: BrowserRelayOptions["resolveSession"];
}

function origin(value?: string) {
  if (!value || !URL.canParse(value)) {
    return;
  }
  const url = new URL(value);
  return url.protocol === "https:" || url.protocol === "http:" ? url.origin : undefined;
}

/** Bind one host to its server provider. Called by server bootstrap, never by a browser. */
export function createTelemetryHost(options: HostOptions) {
  const telemetry = initializeTelemetry({
    serviceName: options.serviceName,
    ownedOrigins: options.ownedUrls.map(origin).filter((url): url is string => url !== undefined),
  });
  const publicOrigin = origin(options.publicUrl);
  const relay =
    telemetry.mode === "registered" && publicOrigin !== undefined
      ? createBrowserRelay({
          origin: publicOrigin,
          resolveOrigin: options.resolveOrigin,
          resolveSession: options.resolveSession,
        })
      : undefined;
  function firstParty(request: Request, route: string) {
    if (request.method !== "POST" || route !== "/api/v1/inquiries") {
      return false;
    }
    try {
      const supplied = request.headers.get("origin");
      return (
        supplied !== null &&
        supplied !== "null" &&
        supplied === options.resolveOrigin(request) &&
        (publicOrigin === undefined || supplied === publicOrigin)
      );
    } catch {
      return false;
    }
  }
  // The browser's event is untrusted. Never forward its free text, caller-supplied
  // identifiers or diagnostic fields as an authenticated server record.
  const sink = (records: BrowserRecord[]) => {
    for (const record of records) {
      telemetry.logger[record.level](record.event, { source: "browser" });
    }
  };

  return {
    ...telemetry,
    sink,
    browserEnabled: relay !== undefined,
    relay(request: Request) {
      return relay === undefined
        ? Promise.resolve(new Response(null, { status: 404 }))
        : relay.handle(request);
    },
    // Start returns the whole middleware result. Pass only its response to the
    // instrumenter, retaining framework context and the original peer request.
    async run<T extends { response: Response }>(
      request: Request,
      route: string | undefined,
      next: () => Promise<T>,
    ): Promise<T> {
      if (route === undefined || telemetry.mode === "disabled") {
        return next();
      }
      let result: T | undefined;
      const handle = telemetry.instrument(
        async () => {
          result = await next();
          return result.response;
        },
        { route, parent: firstParty(request, route) ? "browser" : "none" },
      );
      await handle(request);
      if (result === undefined) {
        throw new Error("Server middleware did not run");
      }
      return result;
    },
  };
}
