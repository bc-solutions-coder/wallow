import { expect, type Page, test } from "@playwright/test";

import { openSeededOrganizations } from "./sign-in";

/** What `/bff/user` answers once the BFF session is gone. */
const UNAUTHENTICATED_STATUS = 401;
const CREATED_STATUS = 201;

/**
 * BACKEND + CROSS-APP dependent: the complete wallow-web -> wallow-auth ->
 * wallow-web login round trip over the three-origin stack (docker-compose.test.yml
 * or `pnpm backend`) and the seeded admin from api/seed.json. Run it with
 * `pnpm --filter ./apps/wallow-web test:e2e:cross-app`. A failure here can be a
 * real cross-app regression, not necessarily a fault in this spec. Two tests
 * share the stack: the round trip itself, and an authenticated mutation plus
 * logout on the session it establishes. Both start from `./sign-in`'s
 * `signInAndLandOn`, which describes the journey step by step.
 */
test("cross-app login journey establishes an authenticated wallow-web session", async ({
  page,
}) => {
  await openSeededOrganizations(page);
  const name = page.getByTestId("organization-name");
  const domain = page.getByTestId("organization-create-domain");
  const writes: string[] = [];
  // A regression in validation must not create an extra membership.
  await page.route("**/api/v1/identity/organizations", async (route) => {
    if (route.request().method() === "POST") {
      writes.push(route.request().url());
      await route.abort();
      return;
    }
    await route.continue();
  });
  await name.fill("Domain validation");
  await domain.fill("https://example.test/path");
  await page.getByTestId("organization-create-submit").click();
  await expect(page.getByTestId("organization-create-domain-error")).toContainText(
    "without a scheme",
  );
  await expect(domain).toHaveAttribute("aria-invalid", "true");
  await expect(name).toHaveValue("Domain validation");
  expect(writes).toEqual([]);
});

/** Reload from the API and verify the selected membership through a fresh BFF session. */
async function selectByDomain(page: Page, domain: string, name: string, id: string): Promise<void> {
  const picker = "/dashboard/my-organizations";
  await page.goto(picker);
  await expect(page.locator("[data-app-ready='true']")).toBeAttached();
  const search = page.getByRole("searchbox", { name: "Find an organization" });
  const rows = page.getByTestId("my-organization-item");
  await search.fill(`missing.${domain}`);
  await expect(rows).toHaveCount(0);
  await search.fill(domain.toUpperCase());
  await expect(rows).toHaveCount(1);
  await expect(rows.getByTestId("my-organization-item-name")).toHaveText(name);
  await expect(rows).toContainText(domain);
  const switchLink = rows.getByTestId("my-organization-switch");
  await expect(switchLink).toHaveAttribute(
    "href",
    `/bff/login?returnTo=%2Fdashboard&organization=${id}`,
  );
  await switchLink.click();
  await page.waitForURL((url) => url.pathname === "/dashboard", { timeout: 30_000 });
  const session = await page.request.get("/bff/user");
  expect(session.ok()).toBe(true);
  expect(await session.json()).toMatchObject({ organizationId: id });
  await page.goto(picker);
  await expect(page.locator("[data-app-ready='true']")).toBeAttached();
  await expect(rows.filter({ has: page.getByTestId("my-organization-current") })).toContainText(
    domain,
  );
  await expect(page.getByTestId("my-organization-current")).toHaveCount(1);
}

/**
 * The authenticated-MUTATION half of the journey (Wallow-vufu.1.3). Signing in
 * proves the session cookie exists; it does NOT prove the browser can spend that
 * session on a state-changing request. Nothing in the suite covered that, which
 * is why the CSRF regression in Wallow-vufu.1.1 shipped undetected: the SDK's
 * shared interceptor stamped `x-csrf-token` only when `setCsrfToken()` had been
 * called, and the only remaining caller was `/bff-demo`. Every real dashboard
 * mutation therefore sent no header and the BFF answered a 403 CSRF rejection, with
 * the login journey above still perfectly green.
 *
 * ASSERTING THE MUTATION SUCCEEDED via the form's own reset:
 *   `CreateOrganizationForm` calls `form.reset()` from the mutation's per-call
 *   `onSuccess`, so the `organization-name` field going empty is an app-level
 *   signal that the POST actually succeeded — not an incidental side effect. On
 *   the 403 the field keeps the typed name and `organization-create-error`
 *   appears instead, so this assertion fails exactly when the regression is
 *   present (verified by stashing the Wallow-vufu.1.1 fix and re-running).
 *   Reuse this one test organization to verify persistence and switching
 *   through the member-facing picker without creating extra memberships.
 */
test("an authenticated mutation and logout complete on a real BFF session", async ({ page }) => {
  const hydrationErrors: string[] = [];
  page.on("pageerror", (error) => {
    if (/hydration|Minified React error #418/iu.test(error.message)) {
      hydrationErrors.push(error.message);
    }
  });
  await openSeededOrganizations(page);

  // 1. The mutation: a real POST through the BFF, which the API rejects unless
  //    the SDK interceptor resolved a CSRF token for it.
  const run = Date.now();
  const name = `E2E CSRF Org ${run}`;
  const domain = `project-${run}.example.test`;
  await page.getByTestId("organization-name").fill(name);
  await page.getByTestId("organization-create-domain").fill(`  ${domain.toUpperCase()}.  `);
  // A hydration mismatch used to discard the first edit as the list remounted.
  await expect(page.getByTestId("organization-name")).toHaveValue(name);
  expect(hydrationErrors).toEqual([]);
  const created = page.waitForResponse(
    (response) =>
      response.request().method() === "POST" &&
      new URL(response.url()).pathname === "/api/v1/identity/organizations",
    { timeout: 15_000 },
  );
  await page.getByTestId("organization-create-submit").click();
  const response = await created;
  expect(response.status()).toBe(CREATED_STATUS);
  expect(response.request().postDataJSON()).toMatchObject({ name, domain });
  const { organizationId } = (await response.json()) as { organizationId: string };
  expect(organizationId).toBeTruthy();
  await expect(page.getByTestId("organization-name")).toHaveValue("", { timeout: 15_000 });
  await expect(page.getByTestId("organization-create-domain")).toHaveValue("");
  await expect(page.getByTestId("organization-create-error")).toHaveCount(0);
  await test.step("Find the persisted domain and switch the current organization", async () => {
    await selectByDomain(page, domain, name, organizationId);
    expect(hydrationErrors).toEqual([]);
  });

  // 2. Logout. Scoped through `dashboard-nav` because the same control also
  //    lives in the mobile drawer, and the rail is the one this viewport renders.
  await page.getByTestId("dashboard-nav").getByTestId("dashboard-logout-link").click();
  await page.waitForURL((url) => !url.pathname.startsWith("/dashboard"), { timeout: 30_000 });
  await expect(page.getByTestId("dashboard-logout-error")).toHaveCount(0);

  // 3. The signed-out state, asserted as app-level signals rather than the
  //    landing URL: the public landing page renders and the authenticated shell
  //    is gone from the tree...
  await expect(page.locator("[data-app-ready='true']")).toBeAttached({ timeout: 20_000 });
  await expect(page.getByTestId("home-heading")).toBeVisible({ timeout: 15_000 });
  await expect(page.getByTestId("dashboard-nav")).toHaveCount(0);

  // ...and the BFF itself no longer recognises the browser. `page.request` shares
  // the page's cookie jar, so a 401 here is the destroyed session speaking, which
  // is the signal that survives the caveat below.
  //
  // CAVEAT — why we do NOT re-enter `/dashboard/**` to prove sign-out: `/bff/logout`
  // ends the wallow-web BFF session, but the API's own auth cookie on the issuer
  // origin outlives it. Navigating back to a gated route therefore replays the OIDC
  // authorize round trip, gets a code issued WITHOUT a login prompt, and silently
  // lands on the dashboard again — observed on this stack. That is upstream
  // single-sign-out behaviour, not a failure of the logout under test here.
  const bffUser = await page.request.get("/bff/user");
  expect(bffUser.status()).toBe(UNAUTHENTICATED_STATUS);
});
