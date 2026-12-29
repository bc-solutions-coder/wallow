import { createSdkHarness, routeHarness } from "@bc-solutions-coder/testing/sdk-harness";
import { renderWithWallow } from "@bc-solutions-coder/testing/render-with-wallow";
import { page, userEvent } from "vitest/browser";
import { expect, it } from "vitest";
import { organizationClientsListQueryKey, queriesForOperation } from "../api";
import { OrganizationDetail } from "./OrganizationDetail";

const control = (id: string) => page.getByTestId(`organization-detail-${id}`);
const click = (id: string) => userEvent.click(control(id));
const alpha = {
  clientId: "alpha",
  name: "Alpha",
  kind: "application",
  status: "active",
  redirectUris: ["https://app.example/cb"],
  postLogoutRedirectUris: [],
  backchannelLogoutUri: null,
  backchannelLogoutSessionRequired: false,
  scopes: ["openid"],
  createdByUserId: "u1",
  createdAt: "2026-08-30T00:00:00Z",
  refreshTokenLifetime: 86400,
};
const beta = { ...alpha, clientId: "beta", name: "Beta", refreshTokenLifetime: 7200 };
async function mount() {
  const harness = createSdkHarness();
  const path = "/v1/identity/organizations/o1";
  routeHarness(
    harness,
    {
      [`GET ${path}`]: { id: "o1", name: "Acme", domain: null, memberCount: "1" },
      [`GET ${path}/clients`]: [alpha, beta],
      [`PATCH ${path}/clients/beta`]: beta,
      [`POST ${path}/clients`]: {
        client: { ...alpha, clientId: "gamma", name: "Gamma" },
        clientSecret: "fixture",
        issuer: "https://auth.example",
        apiBaseUrl: "https://api.example",
      },
    },
    { fallback: [] },
  );
  const { queryClient } = renderWithWallow(<OrganizationDetail orgId="o1" />, { harness });
  await expect.element(control("application-settings").nth(1)).toBeVisible();
  return { harness, queryClient };
}
async function startRegistration() {
  const { harness } = await mount();
  await click("register-open");
  await userEvent.fill(control("register-name"), "Gamma");
  await userEvent.fill(control("register-refresh-token-lifetime"), "120");
  await click("register-next");
  await userEvent.fill(control("register-redirect-uris"), "https://app.example/cb");
  await userEvent.fill(control("register-post-logout-redirect-uris"), "https://app.example/bye");
  await click("register-next");
  await click("register-next");
  await click("register-next");
  return harness;
}
it("never sends Alpha's draft lifetime to Beta", async () => {
  const { harness } = await mount();
  const settings = control("application-settings");
  await userEvent.click(settings.first());
  await userEvent.fill(control("client-settings-lifetime"), "3600");
  expect(settings.nth(1).element()).toBeDisabled();
  expect(control("application-rotate").first().element()).toBeDisabled();
  await click("client-settings-close");
  await expect.element(settings.first()).toHaveFocus();
  await userEvent.click(settings.nth(1));
  expect(control("client-settings-lifetime").element()).toHaveValue("7200");
  await userEvent.fill(control("client-settings-logout"), "https://app.example/bye");
  await userEvent.fill(control("client-settings-redirects"), "http://invalid.example/cb");
  expect(control("client-settings-save").element()).toBeDisabled();
  await userEvent.fill(control("client-settings-redirects"), "https://app.example/new");
  await click("client-settings-save");
  await expect.poll(() => harness.calls.find((c) => c.method === "PATCH")).toBeDefined();
  expect(
    harness.calls.find((c) => c.method === "PATCH" && c.path.endsWith("/beta"))?.body,
  ).toMatchObject({
    refreshTokenLifetime: 7200,
    redirectUris: ["https://app.example/new"],
    postLogoutRedirectUris: ["https://app.example/bye"],
  });
});
it("closes a stale editor when the selected client disappears", async () => {
  const { harness, queryClient } = await mount();
  await userEvent.click(control("application-settings").first());
  await expect.element(control("client-settings-save")).toBeVisible();
  harness.resolveJson([beta]);
  // Simulate an updated ledger from another admin.
  await queryClient.invalidateQueries(
    queriesForOperation(organizationClientsListQueryKey({ path: { orgId: "o1" } })),
  );
  await expect.element(page.getByText("This application is no longer available.")).toBeVisible();
  expect(control("client-settings-save").elements()).toHaveLength(0);
  await userEvent.click(page.getByRole("button", { name: "Close", exact: true }));
  expect(control("application-settings").first().element()).toBeEnabled();
});
it("keeps the one-time secret available until Done", async () => {
  await startRegistration();
  await click("register-submit");
  await expect.element(control("register-success")).toBeVisible();
  const trigger = control("application-settings").first();
  expect(trigger.element()).toBeDisabled();
  expect(control("register-success").elements()).toHaveLength(1);
});
it("prevents cancelling while registration is in flight", async () => {
  const harness = await startRegistration();
  harness.pending();
  await click("register-submit");
  await expect.poll(() => harness.calls.some((c) => c.method === "POST")).toBe(true);
  expect(control("register-cancel").element()).toBeDisabled();
});
it.each([320, 375, 768, 1440])("fits organization controls at %i pixels", async (viewportWidth) => {
  const { innerWidth: width, innerHeight: height } = globalThis;
  await page.viewport(viewportWidth, 812);
  try {
    await mount();
    await click("register-open");
    const doc = document.documentElement;
    expect(doc.scrollWidth).toBeLessThanOrEqual(doc.clientWidth);
  } finally {
    await page.viewport(width, height);
  }
});
it("does not allow overwriting branding after a failed read", async () => {
  const { harness } = await mount();
  harness.rejectJson({ title: "Unavailable", status: 503 }, 503);
  await userEvent.click(control("application-branding").first());
  await expect.poll(() => harness.calls.some((c) => c.path.endsWith("/branding"))).toBe(true);
  await expect.element(control("branding-read-error")).toBeVisible();
  expect(control("branding-save").elements()).toHaveLength(0);
  harness.resolveJson({
    clientId: "alpha",
    displayName: "Alpha",
    tagline: "Existing tagline",
    logoUrl: null,
    themeJson: null,
  });
  await click("branding-read-error-retry");
  await expect.element(control("branding-tagline")).toHaveValue("Existing tagline");
  expect(harness.calls.some((call) => call.method === "PUT")).toBe(false);
});
it("resets the revoke choice after a successful rotation", async () => {
  const { harness } = await mount();
  const rotate = control("application-rotate").first();
  await userEvent.click(rotate);
  await click("application-rotate-revoke");
  harness.respond((call) =>
    Response.json(
      call.method === "POST"
        ? {
            client: alpha,
            clientSecret: "dummy",
            issuer: "https://auth.example",
            apiBaseUrl: "https://api.example",
          }
        : [alpha, beta],
    ),
  );
  await click("application-rotate-confirm");
  await click("register-done");
  await userEvent.click(rotate);
  await expect.element(control("application-rotate-revoke")).toBeVisible();
  expect(control("application-rotate-revoke").element()).not.toBeChecked();
});
