import { definePlugin } from "nitro";

// Wait for outstanding request handlers before draining the worker's exporters.
export default definePlugin((app) => {
  app.hooks.hook("close", async () => {
    const worker = globalThis as typeof globalThis & {
      wallowAuthTelemetry?: { shutdown: () => Promise<void> };
    };
    await worker.wallowAuthTelemetry?.shutdown();
    delete worker.wallowAuthTelemetry;
  });
});
