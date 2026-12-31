import { createSdkHarness, type SdkHarness } from "@bc-solutions-coder/testing/sdk-harness";
import { renderWithWallow } from "@bc-solutions-coder/testing/render-with-wallow";
import { page, userEvent } from "vitest/browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import { inquiryPages } from "../api";
import { InquiryList } from "./InquiryList";

/**
 * Behaviour spec for the inquiries list page: the rows, the per-row status, the
 * empty state and the loading state.
 *
 * Every state is driven from the transport rather than the cache — list and
 * empty via `harness.resolveJson`, loading by leaving the request never-settling
 * (`harness.pending()`).
 */

/** The transport backing each render, rebuilt per test. */
let harness: SdkHarness;

describe("InquiryList", () => {
  beforeEach(() => {
    harness = createSdkHarness();
  });

  it("renders each seeded inquiry as an inquiry-item element", async () => {
    harness.resolveJson({
      nextCursor: null,
      items: [
        {
          id: "i1",
          name: "Ada Lovelace",
          email: "ada@example.com",
          company: null,
          projectType: "web-app",
          status: "New",
          createdAt: "2026-07-15T00:00:00Z",
        },
        {
          id: "i2",
          name: "Grace Hopper",
          email: "grace@example.com",
          company: "Navy",
          projectType: "consulting",
          status: "Contacted",
          createdAt: "2026-07-14T00:00:00Z",
        },
      ],
    });

    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });

    await expect.element(page.getByTestId("inquiry-item").first()).toBeInTheDocument();
    expect(page.getByTestId("inquiry-item").elements()).toHaveLength(2);
    await expect.element(page.getByText("Ada Lovelace")).toBeInTheDocument();
    await expect.element(page.getByText("Grace Hopper")).toBeInTheDocument();

    // The company line is optional: Ada has none, so it stays absent rather than empty.
    const companies = page.getByTestId("inquiry-item-company").elements();
    expect(companies).toHaveLength(1);
    expect(companies[0]?.textContent).toBe("Navy");
  });

  it("shows the status for each inquiry", async () => {
    harness.resolveJson({
      nextCursor: null,
      items: [
        {
          id: "i1",
          name: "Ada Lovelace",
          email: "ada@example.com",
          company: null,
          projectType: "web-app",
          status: "New",
          createdAt: "2026-07-15T00:00:00Z",
        },
        {
          id: "i2",
          name: "Grace Hopper",
          email: "grace@example.com",
          company: "Navy",
          projectType: "consulting",
          status: "Contacted",
          createdAt: "2026-07-14T00:00:00Z",
        },
      ],
    });

    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });

    await expect.element(page.getByTestId("inquiry-item-status").first()).toBeInTheDocument();
    const statuses = page.getByTestId("inquiry-item-status").elements();
    expect(statuses).toHaveLength(2);
    expect(statuses.map((el) => el.textContent)).toEqual(["New", "Contacted"]);
  });

  it("renders the empty state and no rows when the inquiry list is empty", async () => {
    harness.resolveJson({ nextCursor: null, items: [] });

    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });

    await expect.element(page.getByTestId("inquiries-empty-state")).toBeInTheDocument();
    expect(page.getByTestId("inquiries-empty-state-icon").element().textContent).toBe("🐷");
    expect(page.getByTestId("inquiries-empty-state-message").element().textContent).toBe(
      "No inquiries yet.",
    );
    expect(page.getByTestId("inquiries-empty-state-description").element().textContent).toBe(
      "Nothing has arrived here. New inquiries show up as soon as one is submitted.",
    );
    expect(page.getByTestId("inquiry-item").elements()).toHaveLength(0);
  });

  it("renders a loading indicator while the list query is pending", async () => {
    harness.pending();

    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });

    await expect.element(page.getByTestId("inquiries-loading")).toBeInTheDocument();
    expect(page.getByTestId("inquiries-loading").element().textContent).toBe("Loading inquiries…");
    expect(page.getByTestId("inquiry-item").elements()).toHaveLength(0);
  });

  afterEach(() => vi.unstubAllGlobals());

  it.each([401, 403])("hides previously loaded rows after a %i response", async (status) => {
    harness.resolveJson({
      items: [{ id: "one", name: "Private row", company: null, status: "New" }],
      nextCursor: "next",
    });
    const scope = { tenantId: "tenant", userId: "reader" };
    const { router, queryClient } = renderWithWallow(<InquiryList scope={scope} />, { harness });
    const { queryKey } = inquiryPages(harness.client, scope);
    const reloadScope = vi.spyOn(router, "invalidate");
    await expect.element(page.getByText("Private row")).toBeInTheDocument();
    harness.rejectJson({ title: "Not authorized" }, status);
    await userEvent.click(page.getByTestId("inquiries-more"));
    await expect.element(page.getByTestId("inquiries-error")).toBeInTheDocument();
    expect(page.getByTestId("inquiry-item").elements()).toHaveLength(0);

    await userEvent.click(page.getByTestId("inquiries-error-retry"));
    expect(reloadScope).toHaveBeenCalledTimes(1);
    expect(queryClient.getQueryData(queryKey)).toBeUndefined();
  });

  it("starts over after a rejected cursor instead of resubmitting it", async () => {
    const row = { id: "one", name: "Previous", company: null, status: "New" };
    harness.resolveJson({ items: [row], nextCursor: "expired" });
    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });
    await expect.element(page.getByText("Previous")).toBeInTheDocument();
    harness.rejectJson({ title: "Invalid cursor" }, 400);
    await userEvent.click(page.getByTestId("inquiries-more"));
    await expect.element(page.getByTestId("inquiries-error")).toBeInTheDocument();
    harness.resolveJson({ items: [{ ...row, name: "Fresh" }], nextCursor: null });
    await userEvent.click(page.getByTestId("inquiries-error-retry"));
    await expect.element(page.getByText("Fresh")).toBeInTheDocument();
    expect(new URL(harness.last!.url).searchParams.has("cursor")).toBe(false);
  });

  it("keeps earlier rows on a failed continuation and resumes at the same cursor", async () => {
    const row = { id: "one", name: "First", company: null, status: "New" };
    harness.resolveJson({ items: [row], nextCursor: "more" });
    renderWithWallow(<InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />, { harness });
    const more = page.getByTestId("inquiries-more");
    await expect.element(more).toBeInTheDocument();
    harness.rejectJson({ title: "Unavailable" }, 503);
    await userEvent.click(more);
    await expect.element(page.getByTestId("inquiries-error")).toBeInTheDocument();
    await expect.element(page.getByText("First")).toBeInTheDocument();
    expect(new URL(harness.last!.url).searchParams.get("cursor")).toBe("more");
    harness.resolveJson({ items: [{ ...row, id: "two", name: "Second" }], nextCursor: null });
    await userEvent.click(more);
    await expect.element(page.getByText("Second")).toBeInTheDocument();
    await expect.element(page.getByText("All inquiries loaded.")).toBeInTheDocument();
    expect(page.getByTestId("inquiry-item").elements()).toHaveLength(2);
    expect(more.elements()).toHaveLength(0);
  });

  it("refetches each loaded page on changes and after reconnect, closing the stream on exit", async () => {
    let stream!: EventSource;
    const close = vi.fn();
    vi.stubGlobal(
      "EventSource",
      class extends EventTarget {
        close = close;
        readonly url: string;
        constructor(url: string) {
          super();
          this.url = url;
          stream = this as unknown as EventSource;
        }
      },
    );
    let version = "before";
    harness.respond(({ url }) => {
      const last = new URL(url).searchParams.has("cursor");
      const id = last ? "two" : "one";
      return Response.json({
        items: [{ id, name: version + id, company: null, status: "New" }],
        nextCursor: last ? null : "more",
      });
    });
    const { unmount } = await renderWithWallow(
      <InquiryList scope={{ tenantId: "tenant", userId: "reader" }} />,
      { harness },
    );
    await userEvent.click(page.getByTestId("inquiries-more"));
    await expect.element(page.getByText("beforetwo")).toBeInTheDocument();
    expect(stream.url).toBe("/api/events?subscribe=Inquiries");
    version = "updated";
    stream.dispatchEvent(new MessageEvent("message"));
    await expect.element(page.getByText("updatedtwo")).toBeInTheDocument();
    await expect.element(page.getByText("updatedone")).toBeInTheDocument();
    version = "recovered";
    stream.dispatchEvent(new Event("error"));
    stream.dispatchEvent(new Event("open"));
    await expect.element(page.getByText("recoveredtwo")).toBeInTheDocument();
    await unmount();
    expect(close).toHaveBeenCalled();
  });
});
