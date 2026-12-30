import { resolveInternalOrigin } from "@bc-solutions-coder/env/internal-origin";
import { createRequestOriginResolver } from "@bc-solutions-coder/sdk/server/forwarded";
import { createTelemetryHost } from "@bc-solutions-coder/telemetry/server";

// Nitro and Start can load separate copies of a module in a single worker.
// Keep provider ownership on that worker. Request state stays in OTel context.
const worker = globalThis as typeof globalThis & {
  wallowAuthTelemetry?: ReturnType<typeof createTelemetryHost>;
};
const anonymousSession = undefined;
worker.wallowAuthTelemetry ??= createTelemetryHost({
  serviceName: "wallow-auth",
  ownedUrls: [
    process.env.WALLOW_API_INTERNAL_URL ?? "http://localhost:5001",
    resolveInternalOrigin(process.env),
  ],
  publicUrl: process.env.WALLOW_TELEMETRY_PUBLIC_ORIGIN,
  resolveOrigin: createRequestOriginResolver(process.env),
  resolveSession: () => Promise.resolve(anonymousSession),
});
export const telemetry = worker.wallowAuthTelemetry;

export function routeTemplate(path: string): string | undefined {
  if (path === "/telemetry" || path === "/logs" || path === "/health") {
    return undefined;
  }
  if (path.startsWith("/v1/")) {
    return "/v1/*";
  }
  if (path.startsWith("/connect/")) {
    return "/connect/*";
  }
  if (path.startsWith("/.well-known/")) {
    return "/.well-known/*";
  }
  return "/*";
}
