import { describe, expect, it } from "vitest";

import { normalizeDomain, validOptionalDomain } from "./organization-domain";

describe("Organization domain", () => {
  it("normalizes case, surrounding spaces and an absolute DNS name", () => {
    expect(normalizeDomain("  EX-A.mple.  ")).toBe("ex-a.mple");
  });

  const longest = "a".repeat(63);
  const maxDomain = [longest, longest, longest, "a".repeat(61)].join(".");
  it.each(["", "  ", "a.io", "example.CO.UK.", maxDomain])("allows %s", (domain) => {
    expect(validOptionalDomain(domain)).toBe(true);
  });
  it.each([
    ".",
    "example",
    "a.io..",
    "a..io",
    "-a.io",
    "a-.io",
    "a.123",
    "é.io",
    "a.io:443",
    "https://a.io",
    "a.io/path",
    `${longest}b.io`,
    `${maxDomain}a`,
  ])("rejects %s", (domain) => {
    expect(validOptionalDomain(domain)).toBe(false);
  });
});
