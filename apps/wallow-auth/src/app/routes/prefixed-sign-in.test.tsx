import { renderWithWallow } from "@bc-solutions-coder/testing/render-with-wallow";
import { createPassthroughHarness } from "@bc-solutions-coder/testing/sdk-harness";
import { page } from "vitest/browser";
import { expect, it, vi } from "vitest";
import { InvitationScreen } from "@features/invitation";
import { RegisterForm } from "@features/register";

vi.mock("@shared/lib/base-path", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@shared/lib/base-path")>();
  return {
    ...actual,
    BASE_PATH: "/auth",
    toAppHref: (path: string) => actual.toAppHref(path, "/auth"),
  };
});

it("keeps the invitation recovery link within the auth prefix", async () => {
  const harness = createPassthroughHarness();
  renderWithWallow(<InvitationScreen token={undefined} isAuthenticated={false} />, { harness });
  await expect
    .element(page.getByRole("link", { name: /back to sign in/iu }))
    .toHaveAttribute("href", "/auth/login");
});

it("keeps the registration sign-in link and its encoded return path under the auth prefix", async () => {
  const harness = createPassthroughHarness();
  harness.resolveJson([]);
  const returnUrl = "/connect/authorize?client_id=web&scope=openid";
  renderWithWallow(<RegisterForm returnUrl={returnUrl} />, { harness });
  await expect
    .element(page.getByRole("link", { name: "Sign in" }))
    .toHaveAttribute("href", `/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`);
});
