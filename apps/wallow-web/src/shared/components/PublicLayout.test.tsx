import type { ReactNode } from "react";
import { page } from "vitest/browser";
import { render } from "vitest-browser-react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

import {
  FORK_LINKS_GLOBAL_KEY,
  forkBranding,
  forkDocsUrl,
  forkRepositoryUrl,
} from "@bc-solutions-coder/styles";

import { getStartedHref } from "@shared/lib/site-links";

import { PublicLayout } from "./PublicLayout";

// Stub TanStack `Link` to a plain anchor (`to` passed through as `href`) so the
// nav renders without a router. Every other export passes through untouched.
vi.mock("@tanstack/react-router", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@tanstack/react-router")>();
  return {
    ...actual,
    Link: ({
      to,
      children,
      ...rest
    }: { to: string; children?: ReactNode } & Record<string, unknown>) => (
      <a href={to} {...rest}>
        {children}
      </a>
    ),
  };
});

/**
 * The public chrome wraps its children in a navbar (home/logo link to "/",
 * Features/Docs/GitHub links, a "Get Started" CTA into the BFF login) and a
 * footer (Apache 2.0 notice, GitHub + Docs links), so the marketing page is reachable
 * and navigable. Testids take the `public-` page prefix.
 */
describe("PublicLayout", () => {
  it("renders its children (the page body)", async () => {
    await render(
      <PublicLayout>
        <p data-testid="public-body-probe">body</p>
      </PublicLayout>,
    );
    await expect.element(page.getByTestId("public-body-probe")).toBeInTheDocument();
  });

  it("renders a nav home/logo link back to the landing page", async () => {
    await render(<PublicLayout />);
    await expect
      .element(page.getByTestId("public-nav-home"))
      .toHaveAccessibleName(forkBranding.appName);
    await expect.element(page.getByTestId("public-nav-home")).toHaveAttribute("href", "/");
  });

  it("renders the Features/Docs/GitHub nav links", async () => {
    await render(<PublicLayout />);
    await expect.element(page.getByTestId("public-nav-features")).toBeInTheDocument();
    await expect.element(page.getByTestId("public-nav-docs")).toBeInTheDocument();
    await expect.element(page.getByTestId("public-nav-github")).toBeInTheDocument();
  });

  it("renders a Get Started CTA into the BFF login flow", async () => {
    await render(<PublicLayout />);
    const cta = page.getByTestId("public-nav-get-started");
    await expect.element(cta).toBeInTheDocument();
    expect(cta.element().getAttribute("href") ?? "").toContain("/bff/login");
    await expect.element(cta).toHaveAttribute("href", getStartedHref);
  });

  it("renders a footer with the Apache 2.0 license notice and GitHub/Docs links", async () => {
    await render(<PublicLayout />);
    const footer = page.getByTestId("public-footer");
    await expect.element(footer).toMatchTextContent("Apache 2.0 Licensed");
    await expect.element(page.getByTestId("public-footer-github")).toBeInTheDocument();
    await expect.element(page.getByTestId("public-footer-docs")).toBeInTheDocument();
  });
});

/**
 * The chrome's GitHub/Docs targets come from `@bc-solutions-coder/styles`, so
 * nav and footer cannot drift apart or point at the upstream repository.
 * Nothing here mocks the package, so these run against the real branding values.
 */
describe("PublicLayout link targets", () => {
  it("points the Features nav link at the landing page's features section", async () => {
    await render(<PublicLayout />);
    await expect
      .element(page.getByTestId("public-nav-features"))
      .toHaveAttribute("href", "/#features");
  });

  it("points both Docs links at the fork's docs site", async () => {
    await render(<PublicLayout />);
    await expect.element(page.getByTestId("public-nav-docs")).toHaveAttribute("href", forkDocsUrl);
    await expect
      .element(page.getByTestId("public-footer-docs"))
      .toHaveAttribute("href", forkDocsUrl);
  });

  it("points both GitHub links at the fork's repository", async () => {
    await render(<PublicLayout />);
    await expect
      .element(page.getByTestId("public-nav-github"))
      .toHaveAttribute("href", forkRepositoryUrl);
    await expect
      .element(page.getByTestId("public-footer-github"))
      .toHaveAttribute("href", forkRepositoryUrl);
  });

  it("exposes absolute link targets, with the docs site independent of the repository", () => {
    expect(forkRepositoryUrl).toMatch(/^https:\/\/\S+/u);
    expect(forkDocsUrl).toMatch(/^https:\/\/\S+/u);
    // The docs site is its own address, not a path derived from the repository.
    expect(forkDocsUrl).not.toBe(`${forkRepositoryUrl}/tree/main/docs`);
    expect(getStartedHref).toContain("/bff/login");
  });
});

/**
 * A deployment that set `WALLOW_REPOSITORY_URL` / `WALLOW_DOCS_URL`. The shell's
 * inline script writes exactly this global before hydration, which is how a
 * server-resolved link reaches the browser without a provider above the chrome.
 */
describe("PublicLayout under a deployment's own links", () => {
  const deployed = {
    repositoryUrl: "https://git.example.test/acme/app",
    docsUrl: "https://docs.example.test/",
  };

  beforeEach(() => {
    (globalThis as Record<string, unknown>)[FORK_LINKS_GLOBAL_KEY] = deployed;
  });

  afterEach(() => {
    delete (globalThis as Record<string, unknown>)[FORK_LINKS_GLOBAL_KEY];
  });

  it("points every GitHub and Docs link at what the document published", async () => {
    await render(<PublicLayout />);

    await expect
      .element(page.getByTestId("public-nav-github"))
      .toHaveAttribute("href", deployed.repositoryUrl);
    await expect
      .element(page.getByTestId("public-footer-github"))
      .toHaveAttribute("href", deployed.repositoryUrl);
    await expect
      .element(page.getByTestId("public-nav-docs"))
      .toHaveAttribute("href", deployed.docsUrl);
    await expect
      .element(page.getByTestId("public-footer-docs"))
      .toHaveAttribute("href", deployed.docsUrl);
  });
});
