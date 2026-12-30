import { expect, test } from "@playwright/test";

const viewports = [
  { width: 320, height: 640 },
  { width: 375, height: 812 },
  { width: 390, height: 844 },
  { width: 430, height: 932 },
  { width: 667, height: 320 },
  { width: 768, height: 1024 },
  { width: 1440, height: 900 },
];

for (const viewport of viewports) {
  test(`public navigation stays visible at ${viewport.width}px`, async ({ page }) => {
    const { width } = viewport;
    await page.setViewportSize(viewport);
    await page.goto("/");
    await expect(page.locator("[data-app-ready='true']")).toBeAttached({ timeout: 15_000 });
    const start = page.getByTestId("public-nav-get-started");
    const home = page.getByTestId("public-nav-home");
    const features = page.getByTestId("public-nav-features");

    await start.focus();
    await expect(start).toBeInViewport({ ratio: 1 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(width);

    // At 390px the original header fits the viewport, but the brand text
    // overflows its flex item. Measure the content itself.
    const brand = await home.evaluate((link) => {
      const range = document.createRange();
      range.selectNodeContents(link);
      const { right, bottom } = range.getBoundingClientRect();
      return { right, bottom };
    });
    const target = await features.evaluate((link) => {
      const { left, top } = link.getBoundingClientRect();
      return { left, top };
    });
    expect(brand.right <= target.left || brand.bottom <= target.top, `overlap at ${width}px`).toBe(
      true,
    );
  });
}

for (const colorScheme of ["light", "dark"] as const) {
  test(`the mobile homepage extends its ${colorScheme} theme to the viewport edges`, async ({
    page,
  }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.emulateMedia({ colorScheme });
    await page.goto("/");
    await expect(page.locator("[data-app-ready='true']")).toBeAttached();
    await expect(page.locator('meta[name="viewport"]')).toHaveAttribute(
      "content",
      /viewport-fit=cover/u,
    );

    const root = page.locator("html");
    await expect(root).toHaveCSS("color-scheme", colorScheme);
    const surface = await page.getByTestId("public-layout").evaluate((layout) => ({
      background: getComputedStyle(layout).backgroundColor,
      token: getComputedStyle(layout).getPropertyValue("--background").trim(),
    }));
    await expect(root).toHaveCSS("background-color", surface.background);
    await expect(page.locator("body")).toHaveCSS("background-color", surface.background);
    await expect(page.locator('head meta[name="theme-color"]')).toHaveAttribute(
      "content",
      surface.token,
    );
  });
}
