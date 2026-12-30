import { resolveInternalOrigin } from "@bc-solutions-coder/env/internal-origin";
import { createRequestOriginResolver } from "@bc-solutions-coder/sdk/server/forwarded";
import { createTelemetryHost } from "@bc-solutions-coder/telemetry/server";

// Nitro and Start can load separate copies of a module in a single worker.
// Keep provider ownership on that worker. Request state stays in OTel context.
const worker = globalThis as typeof globalThis & {
  wallowWebTelemetry?: ReturnType<typeof createTelemetryHost>;
};
worker.wallowWebTelemetry ??= createTelemetryHost({
  serviceName: "wallow-web",
  ownedUrls: [process.env.BFF_API_BASE_URL, resolveInternalOrigin(process.env)],
  publicUrl: process.env.WALLOW_TELEMETRY_PUBLIC_ORIGIN ?? process.env.OIDC_REDIRECT_URI,
  resolveOrigin: createRequestOriginResolver(process.env),
  resolveSession: async (request) => {
    const { getBffServer } = await import("./bff.server");
    const { readSession } = await import("@bc-solutions-coder/sdk/server");
    const { config, store } = await getBffServer();
    const session = await readSession(request, config, store);
    if (!session?.sessionId) {
      return;
    }
    return {
      userId: session.user.sub,
      sessionId: session.sessionId,
      ...(session.user.organizationId === undefined
        ? {}
        : { organizationId: session.user.organizationId }),
    };
  },
});
export const telemetry = worker.wallowWebTelemetry;

export function routeTemplate(path: string): string | undefined {
  if (path === "/bff/telemetry" || path === "/bff/logs" || path === "/health") {
    return undefined;
  }
  if (path === "/api/v1/inquiries") {
    return "/api/v1/inquiries";
  }
  if (path.startsWith("/api/")) {
    return "/api/*";
  }
  if (path.startsWith("/bff/")) {
    return "/bff/*";
  }
  return "/*";
}
