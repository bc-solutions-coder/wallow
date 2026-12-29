import { expect, test } from "@playwright/test";

import { openSeededOrganizations } from "./sign-in";

// Only mint credentials on e2e.sh's disposable database. A run against a
// developer's existing server exercises the UI with a local response instead.
const disposable = process.env.E2E_DISPOSABLE_STACK === "1";
const CREATED = 201;
for (const kind of ["application", "service-account"] as const) {
  test(`review and register ${kind === "application" ? "an application" : "a service account"}`, async ({
    page,
  }) => {
    const application = kind === "application";
    const prefix = application
      ? "organization-detail-register"
      : "organization-detail-register-service-account";
    const control = (name: string) => page.getByTestId(`${prefix}-${name}`);
    const label = application ? "Dashboard preview" : "Scheduled reader";
    const name = disposable ? `${label} ${Date.now()}` : label;
    await openSeededOrganizations(page);
    await page.getByTestId("organization-item").first().click();
    await expect(page.getByTestId("organization-detail-heading")).toBeVisible();
    let submissions = 0;
    await page.route("**/api/v1/identity/organizations/*/clients", async (route) => {
      if (route.request().method() !== "POST") {
        await route.continue();
        return;
      }
      submissions++;
      const body = route.request().postDataJSON();
      expect(body).toMatchObject({ name, kind });
      if (disposable) {
        await route.continue();
        return;
      }
      await route.fulfill({
        status: CREATED,
        json: {
          client: { ...body, clientId: "preview", status: "active" },
          clientSecret: "test-only",
          issuer: "https://issuer.example",
          apiBaseUrl: "https://api.example",
        },
      });
    });
    await control("open").click();
    await control("name").fill(name);
    await control("next").click();
    if (application) {
      await control("redirect-uris").fill("https://demo.example/cb");
      await control("post-logout-redirect-uris").fill("https://demo.example/bye");
      await control("next").click();
    } else {
      await control("scope-organizations-read").click();
    }
    await control("next").click();
    if (application) {
      await control("next").click();
    }
    await expect(control("review")).toContainText(name);
    expect(submissions).toBe(0);
    const registration = page.waitForResponse(
      (response) => response.request().method() === "POST" && response.url().endsWith("/clients"),
    );
    await control("submit").click();
    const response = await registration;
    expect(response.status()).toBe(CREATED);
    // Never include generated credentials in assertion diffs.
    await expect(control("success")).toBeVisible();
    const secret = await control("client-secret").textContent();
    expect(Boolean(secret?.trim())).toBe(true);
    expect(submissions).toBe(1);
    await control("done").click();
    await expect(control("success")).toHaveCount(0);
    await expect(control("open")).toBeFocused();
    if (disposable) {
      await page.reload();
      await expect(page.getByText(name, { exact: true }).first()).toBeVisible();
      await expect(control("client-secret")).toHaveCount(0);
    }
  });
}
