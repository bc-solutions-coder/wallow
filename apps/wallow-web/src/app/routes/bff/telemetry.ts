import { createFileRoute } from "@tanstack/react-router";

export const Route = createFileRoute("/bff/telemetry")({
  server: {
    handlers: {
      ANY: async ({ request }): Promise<Response> => {
        const { telemetry } = await import("../../lib/telemetry.server");
        return telemetry.relay(request);
      },
    },
  },
});
