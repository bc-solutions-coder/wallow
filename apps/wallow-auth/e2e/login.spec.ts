import { expect, test } from "@playwright/test";

test("the login form protects the first edit while scripts are loading", async ({ page }) => {
  const scripts = Promise.withResolvers<void>();
  await page.route("**/*", async (route) => {
    if (route.request().resourceType() === "script") {
      await scripts.promise;
    }
    await route.continue();
  });

  const email = page.getByTestId("login-email");
  try {
    await page.goto("/login", { waitUntil: "commit" });
    await expect(email).toBeAttached({ timeout: 15_000 });
    await expect(email).toBeDisabled();
    await expect(page.getByTestId("login-forgot-password")).toBeEnabled();
    await email.evaluate((input) => input.focus());
    await expect(email).not.toBeFocused();
  } finally {
    scripts.resolve();
  }

  await expect(page.locator("[data-app-ready='true']")).toBeAttached({ timeout: 15_000 });
  await email.fill("first-edit@example.test");
  await page.getByTestId("login-password").focus();
  await expect(email).toHaveValue("first-edit@example.test");
});

/**
 * Password-login smoke test. Unlike routes.spec.ts this REQUIRES the backend
 * (`pnpm backend` + seeded admin from api/seed.json). A failure here is a bug
 * to file, not necessarily a regression in this app — the login flow crosses
 * the passthrough proxy into Wallow.Api.
 *
 * A direct /login visit carries no OIDC returnUrl, so the screen deliberately
 * stays on /login and renders the signed-in state rather than navigating —
 * `login-signed-in` is the authenticated signal, not a URL change.
 */
test("password login reaches an authenticated state", async ({ page }) => {
  await page.goto("/login");
  await expect(page.locator("[data-app-ready='true']")).toBeAttached({ timeout: 15_000 });
  await page.getByTestId("login-email").fill(process.env.E2E_USER ?? "admin@wallow.dev");
  await page.getByTestId("login-password").fill(process.env.E2E_PASSWORD ?? "Admin123!");
  await page.getByTestId("login-submit").click();
  await expect(page.getByTestId("login-signed-in")).toBeVisible({ timeout: 15_000 });
});

/**
 * The proxied OpenIddict pages are auth-host pages too: a response that comes
 * back through the `/connect/**` passthrough must refuse to be framed exactly
 * like the app's own screens (routes.spec.ts covers those). Any status will do
 * — the headers are stamped by the start middleware, not by the upstream.
 */
test("proxied /connect responses refuse to be framed", async ({ request }) => {
  const response = await request.get("/connect/userinfo", { maxRedirects: 0 });
  const headers = response.headers();
  expect(headers["x-frame-options"]).toBe("DENY");
  expect(headers["content-security-policy"]).toContain("frame-ancestors 'none'");
});
