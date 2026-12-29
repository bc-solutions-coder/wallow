import { expect, test, type Page } from "@playwright/test";

// The first-run project runs before the other Auth specs. A disposable stack
// must exercise admin creation. A provisioned stack must keep setup closed.

const ADMIN_EMAIL = process.env.E2E_USER ?? "admin@wallow.dev";
const ADMIN_PASSWORD = process.env.E2E_PASSWORD ?? "Admin123!";
// The seeded organization's name — the one the dashboard client is bound to.
// Setup states it read-only rather than asking, and enrolls the new
// administrator as its owner instead of founding a sibling.
const SEEDED_ORGANIZATION_NAME = "Wallow";

const FIRST_RUN_TIMEOUT_MS = 90_000;
const SLOW_BACKEND_TIMEOUT_MS = 15_000;

async function createAdministrator(page: Page): Promise<void> {
  // While no administrator exists, /login's beforeLoad forwards every visitor
  // to /setup — the redirect is the app-level signal, seen as the setup screen.
  await page.goto("/login");
  await expect(page.locator("[data-app-ready='true']")).toBeAttached({
    timeout: SLOW_BACKEND_TIMEOUT_MS,
  });
  await expect(page.getByTestId("setup-heading")).toBeVisible();

  await page.getByTestId("setup-email").fill(ADMIN_EMAIL);
  await page.getByTestId("setup-password").fill(ADMIN_PASSWORD);
  await expect(page.getByTestId("setup-email")).toHaveValue(ADMIN_EMAIL);
  await page.getByTestId("setup-confirm-password").fill(ADMIN_PASSWORD);
  await page.getByTestId("setup-first-name").fill("Admin");
  await page.getByTestId("setup-last-name").fill("User");
  await expect(page.getByTestId("setup-organization-name")).toHaveValue(SEEDED_ORGANIZATION_NAME);
  await expect(page.getByTestId("setup-organization-name")).toHaveAttribute("readonly", "");
  await expect(page.getByTestId("setup-organization-seeded")).toBeVisible();
  await page.getByTestId("setup-submit").click();

  await expect(page.getByTestId("setup-success-heading")).toBeVisible({
    timeout: SLOW_BACKEND_TIMEOUT_MS,
  });

  // The success card's link is a full document navigation on purpose, so the
  // login gate re-reads setup status — now complete — and stays on /login.
  await page.getByTestId("setup-signin-link").click();
  await expect(page.locator("[data-app-ready='true']")).toBeAttached({
    timeout: SLOW_BACKEND_TIMEOUT_MS,
  });
  await expect(page.getByTestId("login-email")).toBeVisible();
}

test("first run: provision the administrator if needed, then require sign-in", async ({
  page,
  request,
}) => {
  // A new installation needs three document loads, setup and a real sign-in.
  test.setTimeout(FIRST_RUN_TIMEOUT_MS);
  const probe = await request.get("/v1/identity/setup/status");
  await expect(probe).toBeOK();
  const { setupRequired } = (await probe.json()) as { setupRequired?: boolean };
  expect(typeof setupRequired).toBe("boolean");
  if (process.env.E2E_SEED_ADMIN_EMAIL === "") {
    expect(setupRequired, "the stack was seeded without an admin, yet setup is not open").toBe(
      true,
    );
  }
  if (setupRequired) {
    await createAdministrator(page);
  }

  // Even a fresh visit to the bootstrap URL must no longer offer the form.
  await page.goto("/setup");
  await expect(page).toHaveURL(/\/login(?:[?#].*)?$/u);
  await expect(page.locator("[data-app-ready='true']")).toBeAttached({
    timeout: SLOW_BACKEND_TIMEOUT_MS,
  });
  await expect(page.getByTestId("setup-heading")).toHaveCount(0);
  await page.getByTestId("login-email").fill(ADMIN_EMAIL);
  await page.getByTestId("login-password").fill(ADMIN_PASSWORD);
  await page.getByTestId("login-submit").click();
  await expect(page.getByTestId("login-signed-in")).toBeVisible({
    timeout: SLOW_BACKEND_TIMEOUT_MS,
  });
});
