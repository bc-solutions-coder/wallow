import { randomUUID } from "node:crypto";
import { expect, test } from "@playwright/test";
import { openSeededOrganizations } from "./sign-in";

interface Span {
  spanId: string;
  parentSpanId?: string;
  kind: string | number;
  name: string;
  links?: { spanId: string; traceId: string }[];
  attributes?: { key: string; value?: { stringValue?: string } }[];
}

interface Batch {
  scopeSpans: { scope: { name: string }; spans: Span[] }[];
}

const spanKind = { client: 3, server: 2, consumer: 5 };
const FIRST_POLL_MS = 1000;
const SECOND_POLL_MS = 2500;
const LATER_POLL_MS = 5000;
const intervals = [FIRST_POLL_MS, SECOND_POLL_MS, LATER_POLL_MS];
const client = (s: Span) => s.kind === spanKind.client || s.kind === "SPAN_KIND_CLIENT";
const server = (s: Span) => s.kind === spanKind.server || s.kind === "SPAN_KIND_SERVER";
const grafana = process.env.E2E_TELEMETRY_GRAFANA;
const token = process.env.E2E_TELEMETRY_GRAFANA_TOKEN;
const viaBff = process.env.E2E_TELEMETRY_TOPOLOGY !== "caddy";
const spanHex = (id = "") =>
  /^[a-f\d]{16}$/iu.test(id) ? id.toLowerCase() : Buffer.from(id, "base64").toString("hex");
const traceHex = (id: string) =>
  /^[a-f\d]{32}$/iu.test(id) ? id.toLowerCase() : Buffer.from(id, "base64").toString("hex");

// Only enable in the disposable seeded stack with a local mail sink and private read access.
test("inquiry connects the browser, API, database and notification consumer", async ({
  page,
  playwright,
}) => {
  test.skip(
    !grafana || !token || process.env.E2E_TELEMETRY_LOCAL_DELIVERY !== "true",
    "Requires the registered observability fixture",
  );
  const journeyTimeout = 150_000;
  test.setTimeout(journeyTimeout);
  const marker = randomUUID();
  await openSeededOrganizations(page);
  await page.goto("/dashboard/inquiries");
  await expect(page.locator('meta[name="wallow-telemetry"]')).toBeAttached();
  await page.getByTestId("inquiry-name").fill("Telemetry Fixture");
  await page.getByTestId("inquiry-email").fill("fixture@example.invalid");
  await page.getByTestId("inquiry-phone").fill("2025550100");
  await page.getByTestId("inquiry-message").fill(marker);
  const select = async (field: string, label: string) => {
    await page.getByTestId(`inquiry-${field}`).click();
    await page.getByRole("option", { name: label, exact: true }).click();
  };
  await select("project-type", "Web Application");
  await select("budget-range", "$15,000 - $50,000");
  await select("timeline", "1 - 3 months");
  const sent = page.waitForRequest(
    (req) => req.method() === "POST" && new URL(req.url()).pathname === "/api/v1/inquiries",
  );
  await page.getByTestId("inquiry-submit").click();
  await expect(page.getByTestId("inquiry-success")).toBeVisible();
  const inquiry = await sent;
  const headers = await inquiry.allHeaders();
  expect(headers.baggage).toBeUndefined();
  expect(headers.tracestate).toBeUndefined();
  expect(headers.traceparent).toMatch(/^00-[a-f\d]{32}-[a-f\d]{16}-01$/u);
  const [, traceId, browserId] = headers.traceparent!.split("-");
  const reader = await playwright.request.newContext({
    baseURL: grafana,
    extraHTTPHeaders: { Authorization: `Bearer ${token}` },
  });
  try {
    await expect
      .poll(
        async () => {
          const trace = await reader.get(`/api/datasources/proxy/uid/tempo/api/traces/${traceId}`, {
            maxRedirects: 0,
          });
          if (!trace.ok()) {
            return "trace unavailable";
          }
          const body = (await trace.json()) as { batches?: Batch[]; resourceSpans?: Batch[] };
          if (JSON.stringify(body).includes(marker)) {
            return "private inquiry data in trace";
          }
          const spans = (body.batches ?? body.resourceSpans ?? []).flatMap((batch) =>
            batch.scopeSpans.flatMap(({ scope, spans: records }) =>
              records.map((span) => ({ ...span, scope: scope.name })),
            ),
          );
          const childOf = (parent?: Span) => (s: Span) =>
            Boolean(parent && spanHex(s.parentSpanId) === spanHex(parent.spanId));
          const browser = spans.find((s) => client(s) && spanHex(s.spanId) === browserId);
          const first = spans.filter(childOf(browser)).find((s) => server(s));
          const outbound = spans.filter(childOf(first)).find((s) => client(s));
          const api = viaBff ? spans.filter(childOf(outbound)).find((s) => server(s)) : first;
          if (!api) {
            return "missing HTTP parent";
          }
          const descendants = new Set([spanHex(api.spanId)]);
          while (descendants.size < spans.length) {
            const before = descendants.size;
            for (const span of spans) {
              if (
                descendants.has(spanHex(span.parentSpanId)) ||
                span.links?.some(
                  (link) =>
                    traceHex(link.traceId) === traceId && descendants.has(spanHex(link.spanId)),
                )
              ) {
                descendants.add(spanHex(span.spanId));
              }
            }
            if (descendants.size === before) {
              break;
            }
          }
          const work = spans.filter((span) => descendants.has(spanHex(span.spanId)));
          if (
            !work.some(
              (span) =>
                /npgsql/iu.test(span.scope) ||
                span.attributes?.some((a) => a.key.startsWith("db.system")),
            )
          ) {
            return "missing database span";
          }
          if (
            !work.some(
              (span) =>
                (span.kind === spanKind.consumer || span.kind === "SPAN_KIND_CONSUMER") &&
                span.attributes?.some(
                  (a) =>
                    a.key === "message_type" && a.value?.stringValue === "InquirySubmittedEvent",
                ),
            )
          ) {
            return "missing notification consumer";
          }
          const logs = await reader.get("/api/datasources/proxy/uid/loki/loki/api/v1/query_range", {
            params: { query: `{service_namespace=~".+"} | trace_id="${traceId}"` },
            maxRedirects: 0,
          });
          if (!logs.ok()) {
            return "logs unavailable";
          }
          const records = await logs.text();
          if (records.includes(marker)) {
            return "private inquiry data in logs";
          }
          return records.includes(traceId!) && work.some((s) => records.includes(spanHex(s.spanId)))
            ? "joined"
            : "missing correlated log";
        },
        { timeout: 90_000, intervals },
      )
      .toBe("joined");
  } finally {
    await reader.dispose();
  }
});
