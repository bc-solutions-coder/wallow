import { parseEnv } from "node:util";
import { loadBffConfigFromEnv } from "@bc-solutions-coder/sdk/server";
import { describe, expect, it } from "vitest";
import {
  buildEnvBlock,
  isValidRefreshLifetime,
  toUriList,
  validateStep,
  type RegisterValues,
} from "./registration";

const values: RegisterValues = {
  name: "Dashboard",
  redirectUris: "https://app.example/cb",
  postLogoutRedirectUris: "https://app.example/",
  backchannelLogoutUri: "",
  backchannelLogoutSessionRequired: false,
  refreshTokenLifetime: "",
  brandingDisplayName: "",
  brandingTagline: "",
  enableObservability: false,
  scopes: ["openid"],
};
const response = {
  client: {
    clientId: "dashboard",
    name: values.name,
    kind: "application",
    status: "active",
    createdByUserId: "owner",
    createdAt: "2026-01-01T00:00:00Z",
    redirectUris: [values.redirectUris],
    postLogoutRedirectUris: [values.postLogoutRedirectUris],
    scopes: values.scopes,
  },
  clientSecret: "test-secret",
  issuer: "https://auth.example",
  apiBaseUrl: "https://api.example",
};
describe("Registration", () => {
  it.each(["", "60", "31536000"])("accepts lifetime %s", (value) => {
    expect(isValidRefreshLifetime(value)).toBe(true);
  });
  it.each(["59", "31536001", "60.5", "1e3"])("rejects lifetime %s", (value) => {
    expect(isValidRefreshLifetime(value)).toBe(false);
  });
  it("normalizes multiline callbacks and accepts loopback redirects", () => {
    const redirectUris = "  http://localhost:3000/cb\r\n\n http://[::1]/cb  ";
    expect(toUriList(redirectUris)).toEqual(["http://localhost:3000/cb", "http://[::1]/cb"]);
    expect(validateStep("application", "redirects", { ...values, redirectUris })).toEqual({});
  });
  it.each([
    "relative",
    "http://app.example",
    "https://app.example/#fragment",
    "http://localhost.example",
    "http://127.example",
  ])("rejects callback %s", (redirectUris) => {
    expect(
      validateStep("application", "redirects", { ...values, redirectUris }).redirectUris,
    ).toBeDefined();
  });
  it("keeps scope errors on Scopes and ignores application redirects for service accounts", () => {
    const empty = { ...values, redirectUris: "", postLogoutRedirectUris: "", scopes: [] };
    expect(validateStep("service-account", "basics", empty)).toEqual({});
    expect(validateStep("service-account", "scopes", empty)).toEqual({
      scopes: ["Choose at least one scope"],
    });
    expect(validateStep("service-account", "redirects", empty)).toEqual({});
    expect(validateStep("application", "redirects", empty).postLogoutRedirectUris).toBeDefined();
  });
  it("builds a configuration the SDK can load", () => {
    const env = parseEnv(buildEnvBlock("application", response));
    expect(loadBffConfigFromEnv(env).postLogoutRedirectUri).toBe(values.postLogoutRedirectUris);
  });
  it("leaves the cookie key and original settings alone on rotation", () => {
    expect(buildEnvBlock("application", response, true)).toBe("OIDC_CLIENT_SECRET=test-secret");
  });
});
