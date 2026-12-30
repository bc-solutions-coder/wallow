import { expect, test } from "@playwright/test";

/**
 * Both public routes must hydrate without a running API. The landing route
 * checks `ensureCurrentUser` during SSR. An absent session yields a 401 from
 * the local BFF and resolves to an anonymous user. Playwright supplies the
 * BFF configuration needed to handle that first request.
 *
 * The demo fetches `/bff/user` in the browser. Dashboard routes require an
 * actual OIDC login and are covered by the cross-app suite.
 */
const routes: string[] = ["/", "/bff-demo"];

const FIRST_ERROR_STATUS = 400;

for (const route of routes) {
  test(`renders ${route}`, async ({ page }) => {
    const response = await page.goto(route);
    expect(response, `no response for ${route}`).not.toBeNull();
    expect(response!.status(), `${route} returned ${response!.status()}`).toBeLessThan(
      FIRST_ERROR_STATUS,
    );
    await expect(page.locator("[data-app-ready='true']")).toBeAttached({ timeout: 15_000 });
  });
}
