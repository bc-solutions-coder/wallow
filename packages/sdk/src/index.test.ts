// Runtime exports are checked here. scripts/fork-smoke/src/sdk-types.ts checks the packed declarations.
import { describe, expect, it } from "vitest";

import * as browserEntry from "./index";
import * as serverEntry from "./server/index";

import type {
  CookieSessionStoreOptions,
  RedisLike,
  SessionStore,
  ValkeySessionStoreOptions,
} from "./server/index";

/** Value exports the browser entry must expose. */
const BROWSER_VALUE_EXPORTS: readonly string[] = [
  "buildConnectAuthorizeUrl",
  "buildConnectLogoutUrl",
  "buildConsentSubmission",
  "buildExchangeTicketUrl",
  "CONSENT_DECISION_FIELD",
  "CONSENT_DENIED",
  "CONSENT_GRANTED",
  "CONSENT_TOKEN_FIELD",
  "createWallowSdk",
  "getCurrentUser",
  "isSafeMethod",
  "isSafeReturnUrl",
  "loginRedirect",
  "logout",
  "readCsrfCookie",
  "requireAuth",
  "validateRedirectUriArgs",
  "wireCsrfInterceptor",
];

/**
 * Unsupported singleton and convenience exports must remain absent from the browser entry.
 */
const DELETED_LEGACY_SYMBOLS: readonly string[] = [
  "client",
  "configureBffClient",
  "configureWallowClient",
  "configureSsrClient",
  "createConfiguredOnce",
  "createMfaClient",
  "getSsrRequestContext",
  // Use loginRedirect for login navigation and getCurrentUser/currentUserQuery for user data.
  // Logout requires a CSRF-protected request.
  "getUser",
  "login",
  // Consumers use typed CurrentUser data and role helpers from @bc-solutions-coder/auth. Raw OIDC
  // claim decoding belongs to the server entry.
  "getOrgId",
  "getOrgName",
  "getRoles",
  "hasRole",
  "isAdmin",
  "isGlobalAdmin",
  "isOperator",
  // The module-scope CSRF token store: process-global
  // during SSR — the exact cross-user hazard `create-sdk.ts` exists to prevent
  // — and strictly redundant in the browser, where the BFF's non-HttpOnly
  // double-submit cookie is the ONE token source (`readCsrfCookie`).
  "getCsrfToken",
  "setCsrfToken",
  "setSsrRequestContextResolver",
  // Every operation's failure path raises an `ApiFailure`, so nothing unwraps.
  "unwrap",
  "wireSsrCookieInterceptor",
  // ApiFailure and isApiFailure come from @bc-solutions-coder/api-errors, which owns the shared
  // failure brand.
  "isWallowError",
  "WallowError",
];

/**
 * Server-entry symbols the SDK must not export: an upstream body is parsed by
 * `@bc-solutions-coder/api-errors`' `failureFromResponse`, and a body without a
 * code is `Client.UnrecognizedResponse`, not `UNKNOWN`.
 */
const DELETED_SERVER_SYMBOLS: readonly string[] = [
  "CSRF_INVALID_CODE",
  "isWallowError",
  "NETWORK_ERROR_CODE",
  "NETWORK_TIMEOUT_CODE",
  "parseProblemDetails",
  "SESSION_REFRESH_FAILED_CODE",
  "UNKNOWN_ERROR_CODE",
  "WallowError",
];

/**
 * Server-only symbols that must never be reachable from the browser entry —
 * they pull in node/h3/openid-client and have no business in a browser bundle.
 */
const SERVER_ONLY_SYMBOLS: readonly string[] = [
  "CookieSessionStore",
  "ValkeySessionStore",
  "createApiProxy",
  "createBffHandlers",
  "loadBffConfigFromEnv",
  "readSession",
  "writeSession",
];

/** Value exports the server entry must expose. */
const SERVER_VALUE_EXPORTS: readonly string[] = [
  // stores
  "CookieSessionStore",
  "ValkeySessionStore",
  // errors
  "redact",
  "REDACTED",
  "RefreshFailedError",
  // handlers
  "createBffHandlers",
  "readSession",
  "readSessionRef",
  "writeSession",
  "writeSessionRef",
  // proxy
  "createApiProxy",
  "ensureFreshSession",
  "forceRefreshSession",
  "forwardWithResilience",
  "FORWARD_TIMEOUT_MS",
  "MAX_RETRY_AFTER_MS",
  // problem
  "problemResponse",
  // csrf
  "CSRF_HEADER",
  // config
  "loadBffConfigFromEnv",
  "DEFAULT_SESSION_TTL_SECONDS",
];

describe("browser entry (package root export)", () => {
  it.each(BROWSER_VALUE_EXPORTS)("exports %s", (name: string) => {
    expect(Object.keys(browserEntry)).toContain(name);
    expect((browserEntry as unknown as Record<string, unknown>)[name]).toBeDefined();
  });

  it.each(DELETED_LEGACY_SYMBOLS)("no longer exports the retired %s", (name: string) => {
    expect(Object.keys(browserEntry)).not.toContain(name);
  });

  it.each(SERVER_ONLY_SYMBOLS)("does not leak server-only %s", (name: string) => {
    expect(Object.keys(browserEntry)).not.toContain(name);
  });
});

describe("server entry (./server subpath export)", () => {
  it.each(SERVER_VALUE_EXPORTS)("exports %s", (name: string) => {
    expect(Object.keys(serverEntry)).toContain(name);
    expect((serverEntry as unknown as Record<string, unknown>)[name]).toBeDefined();
  });

  it.each(DELETED_SERVER_SYMBOLS)("no longer exports the retired %s", (name: string) => {
    expect(Object.keys(serverEntry)).not.toContain(name);
  });

  it("exports session stores as constructible SessionStore implementations", () => {
    const password: string = "a".repeat(32);
    const redis: RedisLike = {
      get: () => Promise.resolve(null),
      set: () => Promise.resolve("OK" as const),
      del: () => Promise.resolve(0),
      sadd: () => Promise.resolve(1),
      srem: () => Promise.resolve(0),
      smembers: () => Promise.resolve([]),
      expire: () => Promise.resolve(),
    };

    const cookieStore: SessionStore = new serverEntry.CookieSessionStore({
      password,
    } satisfies CookieSessionStoreOptions);
    const valkeyStore: SessionStore = new serverEntry.ValkeySessionStore({
      client: redis,
      password,
    } satisfies ValkeySessionStoreOptions);

    for (const store of [cookieStore, valkeyStore]) {
      expect(typeof store.read).toBe("function");
      expect(typeof store.write).toBe("function");
      expect(typeof store.destroy).toBe("function");
      expect(typeof store.withRefreshLock).toBe("function");
    }
  });

  it("exports RefreshFailedError as a real Error subclass", () => {
    const error: Error = new serverEntry.RefreshFailedError();
    expect(error).toBeInstanceOf(Error);
  });
});
