import { createFileRoute } from "@tanstack/react-router";

export const Route = createFileRoute("/telemetry")({
  server: {
    handlers: {
      ANY: async ({ request }): Promise<Response> => {
        const { telemetry } = await import("@shared/lib/telemetry.server");
        return telemetry.relay(request);
      },
    },
  },
});
