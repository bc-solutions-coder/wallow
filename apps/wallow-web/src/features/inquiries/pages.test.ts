import { QueryClient, dehydrate, hydrate } from "@bc-solutions-coder/query";
import { createSdkHarness } from "@bc-solutions-coder/testing/sdk-harness";
import { sweeps } from "@bc-solutions-coder/testing/invalidation";
import { describe, expect, it } from "vitest";
import { inquiryPages, readInquiryScope, queriesForOperation, queriesWithTag } from "./api";
import { inquiriesGetSummariesQueryKey } from "@bc-solutions-coder/sdk/query";

const page = (name: string) => ({
  items: [{ id: "1", name, company: null, status: "New", createdAt: "2026-01-01T00:00:00Z" }],
  nextCursor: null,
});
const scope = { tenantId: "tenant", userId: "alice" };

describe("dashboard summary cache", () => {
  it("keeps BFF credentials out of loader data and checks the active session", async () => {
    const harness = createSdkHarness();
    harness.resolveJson({ sub: "alice", organizationId: "tenant", csrfToken: "test-only" });
    expect(await readInquiryScope(harness.client)).toEqual(scope);
    expect(harness.last?.path).toBe("/bff/user");
    harness.rejectJson({ title: "Missing session" }, 401);
    expect(await readInquiryScope(harness.client)).toBeNull();
    harness.rejectJson({ title: "Unavailable" }, 503);
    await expect(readInquiryScope(harness.client)).rejects.toBeDefined();
  });

  it("hydrates the first SSR page without another request and keeps another viewer separate", async () => {
    const browser = new QueryClient();
    for (const userId of ["alice", "bob"]) {
      const server = new QueryClient();
      const harness = createSdkHarness();
      harness.resolveJson(page(userId));
      const options = inquiryPages(harness.client, { ...scope, userId });
      await server.ensureInfiniteQueryData(options);
      hydrate(browser, dehydrate(server));
      const result = await browser.fetchInfiniteQuery(options);
      expect(result.pages).toEqual([page(userId)]);
      expect(harness.calls).toHaveLength(1);
      expect(harness.last?.headers["x-wallow-expected-subject"]).toBe(userId);
      expect(harness.last?.headers["x-wallow-expected-organization"]).toBe("tenant");
      expect(harness.last?.path).toBe("/api/v1/inquiries/summaries");
    }
    expect(browser.getQueryCache().getAll()).toHaveLength(2);
  });

  it("isolates late results across tenants, filters and audiences without losing generated predicates", async () => {
    const queries = new QueryClient();
    const harness = createSdkHarness();
    const a = inquiryPages(harness.client, scope, "tenant", " NEW ");
    const b = inquiryPages(harness.client, { ...scope, tenantId: "another" }, "tenant", "new");
    const submitted = inquiryPages(harness.client, scope, "submitted", "new");
    const closed = inquiryPages(harness.client, scope, "tenant", "closed");
    const held = Promise.withResolvers<Response>();
    const sent = Promise.withResolvers<void>();
    harness.respond(() => {
      sent.resolve();
      return held.promise;
    });
    const old = queries.fetchInfiniteQuery(a);
    await sent.promise;
    harness.resolveJson(page("fresh"));
    await queries.fetchInfiniteQuery(b);
    held.resolve(Response.json(page("late")));
    await old;
    expect(queries.getQueryData(b.queryKey)?.pages).toEqual([page("fresh")]);
    expect(queries.getQueryData(a.queryKey)?.pages).toEqual([page("late")]);
    expect(queries.getQueryData(submitted.queryKey)).toBeUndefined();
    expect(queries.getQueryData(closed.queryKey)).toBeUndefined();
    expect(a.queryKey).toEqual(inquiryPages(harness.client, scope, "tenant", "new").queryKey);
    const tenantLists = queriesForOperation(inquiriesGetSummariesQueryKey());
    for (const key of [a.queryKey, b.queryKey, submitted.queryKey, closed.queryKey]) {
      expect(sweeps(queriesWithTag("Inquiries"), key)).toBe(true);
      expect(sweeps(tenantLists, key)).toBe(key !== submitted.queryKey);
    }
    await queries.fetchInfiniteQuery(submitted);
    expect(harness.last?.path).toBe("/api/v1/inquiries/submitted/summaries");
  });

  it("does not replace a denied list with another authorized viewer's data", async () => {
    const queries = new QueryClient();
    const harness = createSdkHarness();
    harness.resolveJson(page("private"));
    await queries.fetchInfiniteQuery(inquiryPages(harness.client, scope));
    harness.rejectJson({ title: "Forbidden" }, 403);
    const other = inquiryPages(harness.client, { ...scope, userId: "bob" });
    await expect(queries.fetchInfiniteQuery(other)).rejects.toBeDefined();
    expect(queries.getQueryData(other.queryKey)).toBeUndefined();
  });
});
