# BFF Pattern Integration Guide

For an app in another repository, start with [Connect an external app](external-app.md).
This reference describes the current checkout; verify package availability before using
its APIs with an older published SDK.

## Overview

A Backend-for-Frontend (BFF) is a confidential OAuth client on the same origin
as your web app. It exchanges authorization codes with PKCE and attaches
access tokens to API requests on the server. Browser JavaScript never needs
the access token, refresh token or client secret. In production, store sessions
in Valkey so the browser receives only a sealed session reference. The SDK’s
development fallback seals the entire session into a cookie.

## Architecture

```mermaid
sequenceDiagram
    participant Browser
    participant BFF as Application BFF
    participant OP as Wallow public issuer
    participant API as Wallow API
    Browser->>BFF: GET /bff/login?returnTo=/
    BFF-->>Browser: Redirect with login transaction cookie
    Browser->>OP: GET /connect/authorize
    OP-->>Browser: Sign in through Auth and consent if needed
    Browser->>BFF: GET /bff/callback?code=...&state=...
    BFF->>API: POST to discovered token endpoint
    BFF->>API: Fetch userinfo if advertised
    BFF-->>Browser: Redirect to / with session and CSRF cookies
    Browser->>BFF: GET /api/v1/identity/users/me
    BFF->>API: GET /v1/identity/users/me with bearer
    API-->>BFF: Current user
    BFF-->>Browser: Current user
```

Wallow.Api hosts the provider. The Auth app serves login and consent pages
and proxies `/connect/*`, `/.well-known/*` and `/v1/*` to the API. Web and
the minimal example each run a separate BFF. The browser can reach the
issuer through Auth or directly at the API, depending on deployment.

## Prerequisites

### 1. Register an OAuth Application in Wallow

Sign in to the Wallow dashboard as an admin or manager of your organization, open
**Organizations → your organization**, and press **Register application** in the
**Applications** ledger. Complete each step with **Next**. Use **Back** to edit previous choices before you register.

| Step      | Field                     | Value                                                                                                                                                                                                                                    |
| --------- | ------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Basics    | Name                      | Required. Immutable registration name; the client id derives from it. The branded display name shown during consent is configured separately.                                                             |
| Redirects | Redirect URIs             | Required, one per line. The full callback URL on your BFF (e.g., `https://myapp.example.com/bff/callback`). Each URI must be absolute, fragment-free, and HTTPS; `http://localhost` (and `127.0.0.1`) may use plain HTTP for local development. |
| Redirects | Post-logout redirect URIs | Required for SDK setup. Where to send the user after logout (e.g., `https://myapp.example.com/`). Same URI rules.                                                                                                                                       |
| Redirects | Back-channel logout URI   | Optional. Absolute, fragment-free URL reachable from Wallow. HTTP is allowed for this confidential server endpoint.                                                                                                                                                                                                                 |
| Scopes    | Scopes                    | At least one. `openid`, `profile`, `email`, and `offline_access` are the login scopes (`openid` is pre-selected); below them is the organization-grantable API scope catalog. Platform-only scopes are listed but cannot be granted.       |

On **Branding**, optionally enter a display name and tagline. On **Review**, confirm the organization, permissions and callback URLs before selecting **Register**.
The organization registration form does not expose a front-channel logout URI. Users
need membership or enrollment in the organization; new organizations default to
invite-only.

Every application is a **confidential client** — there is no public-client option — so
Wallow returns a `client_id` together with a `client_secret`. **The secret is shown exactly
once, on the reveal that follows Register**, alongside a ready-made `.env` block
(`OIDC_ISSUER`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `OIDC_REDIRECT_URI`,
`OIDC_POST_LOGOUT_REDIRECT_URI`, `OIDC_SCOPES`, `BFF_API_BASE_URL`, and a freshly generated
`COOKIE_PASSWORD`) and a quickstart link. Check the URLs below before installing the block in
your BFF’s server-side configuration. The secret cannot be fetched again.
When rotating a secret, replace only `OIDC_CLIENT_SECRET` and keep your existing cookie password.

Because the client is confidential, your BFF authenticates to the token endpoint with its `client_secret` **in addition to** PKCE. Keep the secret in the BFF server process (or a secrets manager) only — never in the browser or in source control.

### 2. Decide Where Your BFF Runs

Run a server process alongside your web app. Keep the client secret and
cookie password there. Provide HTTPS in production and a shared
[session store](#choosing-a-session-store) for revocation across instances.

## The Issuer and Origin Contract

| Setting | Caller | Purpose |
|---------|--------|---------|
| `OIDC_ISSUER` | Browser | Public issuer from discovery, including any path prefix. The SDK pins authorization and end-session redirects to this URL. |
| `OIDC_METADATA_URL` | BFF | Discovery document. Defaults to `{OIDC_ISSUER}/.well-known/openid-configuration`. Override it for an internal address. |
| `BFF_API_BASE_URL` | BFF | Upstream for the `/api` proxy. Include any API base path. |
| `OIDC_REDIRECT_URI` | Browser | Your application’s exact registered callback URL, usually `https://app.example.com/bff/callback`. |
| `OIDC_POST_LOGOUT_REDIRECT_URI` | Browser | Your registered return destination after provider logout, e.g. `https://app.example.com/`. |

The BFF uses the discovered token, userinfo and JWKS addresses as advertised.
They must be reachable from the BFF. Keep internal hostnames out of browser
redirects. See `packages/sdk/src/server/oidc.ts`.

### The issuer differs per environment

| Environment | Browser issuer | Discovery from the BFF | API from the BFF |
|-------------|----------------|------------------------|------------------|
| Local Aspire | `http://localhost:3002` | `http://localhost:5001/.well-known/openid-configuration` | `http://localhost:5001` |
| Docker E2E defaults | `http://localhost:5050` | `http://wallow-api:8080/.well-known/openid-configuration` | `http://wallow-api:8080` |
| Production Compose defaults | `https://wallow.dev/auth` | `http://wallow-api:8080/.well-known/openid-configuration` | `http://wallow-api:8080` |

See `api/src/Wallow.AppHost/Program.cs`, `docker/docker-compose.test.yml`
and `docker/docker-compose.production.yml`. The E2E runner can override the
published API port. An external app outside the Docker network needs
server-reachable addresses for its own environment.

### What breaks when one origin moves

- If the issuer moves, keep the API’s `OpenIddict__Issuer`, discovery issuer
  and each BFF’s `OIDC_ISSUER` in sync. Keep the public path prefix.
- If your app moves, update its registered redirect, post-logout and notification
  URLs and the corresponding BFF settings.
- If the internal network changes, test discovery, the endpoints it advertises
  and the API proxy separately. A working login page proves only browser reachability.

### Identity cookie scope

The API scopes its own auth cookies with `Authentication__CookieDomain`. Under path-based routing
it is the bare host; under subdomain routing it is a leading-dot parent domain, which **widens the
cookie to every subdomain of that parent** — including any host a fork later adds under the same
parent. Set it as narrowly as your topology allows, and never point it at a domain you share with
untrusted hosts. The exact values per topology are in the
[Reverse Proxy guide](../operations/reverse-proxy.md#2-required-configuration-per-service).

BFF cookies are host-only. Ports do not isolate cookies. Give each app a
distinct `BFF_APP_ID` when sharing a host or a Valkey deployment. It namespaces
the default cookie name and Valkey keys. An explicit `COOKIE_NAME` overrides
the derived name. Prefer separate production hosts, because JavaScript can
see multiple `-csrf` cookies on a shared host.

### What the BFF requires from your ingress

The BFF and the API both run behind a TLS-terminating proxy in production, speaking plain HTTP
inside the network. Replacing the reference Caddy ingress with your own is fully supported, but the
replacement inherits a hard contract: **it must send `X-Forwarded-Proto: https` (and
`X-Forwarded-Host`) on every proxied request.** The API side of that requirement — including
`ASPNETCORE_FORWARDEDHEADERS_ENABLED` — is covered in
[Reverse Proxy → Forwarded Headers](../operations/reverse-proxy.md#4-forwarded-headers). Two
consequences land specifically on the BFF:

- **The SSR base URL is derived from the incoming request's scheme.** Server-rendered loaders
  build their base URL from `X-Forwarded-Proto` when it arrives from a peer inside
  `WALLOW_TRUSTED_PROXIES` ([Reverse Proxy → Telling the Node apps which proxy to
  believe](../operations/reverse-proxy.md#telling-the-node-apps-which-proxy-to-believe)),
  falling back to the request's own protocol. Without the header — or with the trusted-proxy
  list unset — SSR computes an `http://` base URL while the browser computes
  `https://`. Both work, but they produce *different* query keys — generated keys embed the base
  URL — so every server-rendered query is re-fetched on hydration instead of being reused.
- **The API's cookie `Secure` flags and redirect URIs depend on it too.** With the header absent,
  the API reconstructs the request as plain HTTP and emits `http://` redirect URIs and discovery
  metadata. The BFF's own session and transaction cookies are not derived from the request — they
  follow the explicit `COOKIE_SECURE` setting, which exists as `false` only for plain-HTTP local
  development (Safari refuses `Secure` cookies over HTTP on `localhost`, which would otherwise
  break the callback). Leave it at its secure default in any TLS deployment.

Terminating TLS at the proxy without forwarding the scheme is the failure mode to watch for: every
service still answers, so nothing looks broken, and the damage is confined to redirect URLs, cookie
flags, and cache reuse.

---

## Authorization Code Flow

1. Navigate to `/bff/login` with a local `returnTo`. The SDK seals the
   verifier, state, nonce and return path in a transaction cookie, then
   redirects to the public authorization endpoint with an S256 PKCE challenge.
2. Wallow handles [authentication and organization selection](../architecture/authentication.md#organization-context)
   and asks for consent when required.
3. The browser returns to `/bff/callback` with `code` and `state`. The BFF
   checks the transaction and state, then exchanges the code using the
   verifier, client credentials and expected nonce.
4. The callback reads the ID token, saves the provider session ID (`sid`)
   when present and overlays userinfo claims when available. It stores the
   session, sets the cookies and redirects to the validated local return path.

### Claims and scopes

`UserinfoClaims.Project` always returns `sub`. Other userinfo fields depend
on granted scopes and available values.

| Scope | Userinfo fields |
|-------|-----------------|
| `profile` | `name`, `given_name`, `family_name`, `org_id`, `org_name` |
| `email` | `email` |
| `roles` | `role` array, when roles are present |

`packages/sdk/src/server/claims.ts` merges `role` and `roles` into `roles`,
maps `org_id` and `org_name` to `organizationId` and `organizationName` and
combines any `permissions` and `scope` claims into `permissions`. This is
a session snapshot. For effective permissions, use the API’s current-user
response. The API expands [permissions per request](../architecture/authorization.md#service-account-permissions).
In particular, `app-` clients use mapped scopes even for signed-in users.
A role name in userinfo does not establish permission to call an action.

A bound client signs users into its registered organization. A first-party
client can select an organization with `loginRedirect(returnTo, { organization })`.
Without a hint, a user with several memberships or none can receive a token
without an organization. Re-read roles and permissions after switching.

## Session Management

`GET /bff/user` returns the session claims and `csrfToken` with
`Cache-Control: no-store`. It does not refresh tokens or call the API.
Both this endpoint and supported `/api/*` requests return `401` Problem Details
with `code` `Bff.SessionMissing` if there is no readable session. The app
decides when to navigate to login.

### Proxying API Calls

The proxy strips `/api`, preserves the upstream base path and supplies the
session bearer. For `POST`, `PUT`, `PATCH` and `DELETE`, it first compares the
`x-csrf-token` header to the token in the session. A missing or incorrect
token returns `403 Bff.CsrfInvalid` before any refresh or upstream call.
The [SDK interceptor](typescript-sdk.md#csrf-protection) reads the companion
cookie on each browser request. Custom routes need their own protection.

## Token Refresh

The API defaults to 15-minute access tokens (`OpenIddict:AccessTokenLifetimeMinutes`).
Use the token response’s `expires_in`. Request `offline_access` for a refresh
token. The [client’s refresh-token lifetime](../getting-started/configuration.md#identity-refresh-token-lifetimes)
and the BFF session TTL are separate limits.

- `packages/sdk/src/server/proxy.ts` refreshes within 30 seconds of access
  token expiry. It stores rotated tokens under the session store’s refresh
  lock and returns updated cookie references when needed.
- An upstream `401` or redirect to the API login page can trigger a forced
  refresh and one replay when a refresh token exists.
- A required refresh that lacks a token, or a failed discovery or token
  exchange during refresh, triggers session teardown. The proxy clears
  cookies and returns `401 Bff.SessionRefreshFailed`. A store or lock fault
  during the freshness check can return the same code while retaining the
  session. See [proxy errors](typescript-sdk.md#the-api-proxy-and-silent-refresh).

## Logout

### BFF-Initiated Logout

Call `logout()` from a browser event handler. It sends a same-origin
`POST /bff/logout` with credentials, echoing the readable CSRF cookie in
`x-csrf-token` unless you pass `{ csrfToken }` explicitly. An ordinary
link or form cannot supply this header.

| Request to `/bff/logout` | Response | Effect |
|--------------------------|----------|--------|
| Method other than POST | `405` with `Allow: POST` | No session or cookie changes |
| POST without a readable session, including an expired seal | `204`, empty body | Clear session and CSRF cookies even without a token. The helper goes to `/`. |
| POST with a live session and missing, empty or mismatched CSRF token | `403 Bff.CsrfInvalid` | Preserve session and cookies. The helper rejects. |
| POST with a live session and matching token | `200`, `Cache-Control: no-store`, JSON `{ "logoutUrl": "…" }` | Destroy the store record, clear cookies and have the browser navigate to `logoutUrl`. |

A live session missing its stored CSRF token also fails the check. The
handler in `packages/sdk/src/server/handlers.ts` returns JSON so the browser
can navigate to the public end-session endpoint. The URL can contain
`id_token_hint`. Keep it out of logs and caches. If the navigation never
happens, local sign-out alone cannot end Wallow SSO. A `204` carries no URL
and makes no claim about an SSO cookie on another origin.

### Logout is global, and Wallow notifies the other applications (front-channel)

The next hop, `GET /connect/logout` on the **issuer**, clears the Identity
cookie. `LogoutController` resolves the user and `sid` from the current
principal or validated hint. When it resolves a session, it requests
revocation of that session’s tokens and notifies participating clients.
The API checks token entries even before access tokens expire.

Wallow can load registered front-channel URLs in hidden iframes before
redirecting to the post-logout destination. Only this response permits frames from
the registered HTTP or HTTPS origins for the current session. The browser policy
excludes query strings, paths and session identifiers. The SDK’s `GET /bff/frontchannel-logout`
only clears the local session when `iss` and `sid` match its issuer and
session. A mismatch or absent session is a silent `200`. A browser may block
iframe cookies or skip this page, leaving stale local state. The organization
registration form offers back-channel registration. See `api/seed.json` for
a seeded `frontchannelLogoutUri` example.

### Back-channel logout: the server-to-server notification

Register a reachable `backchannelLogoutUri` to receive a form-encoded
`logout_token` at `POST /bff/backchannel-logout`. The SDK verifies the
signed token against discovery keys and checks issuer, audience, time,
event and session or subject claims. The receiver uses the store’s
`revokeBySid` or, where applicable, `revokeBySubject` capability. A valid
notification can succeed even when there is no record to remove. Use
Valkey for this feature.

Notification delivery is best-effort. Handle rejected tokens and failed
refreshes even with both channels enabled. See
[receiver setup](typescript-sdk.md#receiving-back-channel-logout) and
[delivery configuration](../getting-started/configuration.md#identity-back-channel-logout).

## Security Notes

### Session Cookie Flags

The SDK defaults to `Secure`, `SameSite=Lax` and `Path=/`. The session
cookie is `HttpOnly`. Its CSRF companion is readable by JavaScript.
`COOKIE_SAMESITE=strict` can withhold the session on the first page load
after a cross-site redirect. Use `COOKIE_SECURE=false` only on local HTTP.

### The Callback Must Stay a Top-Level GET Redirect

Keep the default code response in the query string. The login transaction
cookie lasts ten minutes and always uses `SameSite=Lax` so it can accompany
a top-level GET redirect. A cross-site form POST or iframe may omit that
cookie and cause a `400` at callback.

### Rotating the Cookie Password

`COOKIE_PASSWORD` is a single secret, and replacing it invalidates every sealed cookie at once — every signed-in user is logged out, and every login already in flight fails at the callback. To rotate without that outage, set the optional `COOKIE_PASSWORDS` instead: a JSON object mapping a key ID to a secret.

```bash
COOKIE_PASSWORDS='{"v2":"<32+ char secret>","default":"<the secret you are retiring>"}'
```

The **first key in the object seals** new cookies; **every key in it can unseal**, so cookies written under the old secret keep working until they expire. Set `COOKIE_PASSWORDS` and `COOKIE_PASSWORD` is no longer required (if both are present, `COOKIE_PASSWORDS` wins). This covers the session cookie, the short-lived login-transaction cookie, and the sealed session reference the Valkey store puts in the cookie.

Two constraints the BFF enforces at boot, both of which fail the process with `Invalid BFF environment configuration` rather than at runtime:

- **Key IDs may only contain letters, digits, and underscores** (`/^\w+$/`) — that is all iron-webcrypto will seal with.
- **A key ID may not be all digits.** JavaScript enumerates integer-like object keys ahead of string keys, so `{"2":"new","1":"old"}` would silently make `1` the active key and seal new cookies with the secret you are retiring.

**Your first rotation must name the outgoing secret `default`.** A deployment running on plain `COOKIE_PASSWORD` seals its cookies with no key ID at all, and iron-webcrypto reads a missing key ID back as the literal `default`. Publish that secret as `v1` and every live session 401s on the next request — exactly the outage you were rotating to avoid. Subsequent rotations are free to use any allowed ID, because by then every cookie in the wild carries one.

For a rolling deployment, first install both keys on **every replica** with
the old key first. Then roll out the new key first while keeping both keys.
Wait at least the longer of the transaction lifetime and `SESSION_TTL_SECONDS`
after the last old writer stops. Remove the outgoing key once every cookie
it sealed has expired.

## Choosing a Session Store

`createWallowBffServer()` uses Valkey/Redis when configured with `REDIS_URL`
or a Redis client. Without either, it defaults to cookie storage even in
production. Install the SDK’s optional `redis` peer for the URL-based setup.
For lower-level handlers, use the [same store for both routes](typescript-sdk.md#session-stores).

| Store | State | Local revocation |
|-------|-------|------------------|
| `ValkeySessionStore` | Valkey holds the session. The cookie holds a sealed reference. | Deleting the server record invalidates every reference to it. Supports cross-process refresh locking and back-channel revocation. |
| `CookieSessionStore` | The entire session is sealed into an `HttpOnly` cookie. | Clearing cookies affects the responding browser only. Use for development. |

### Why the cookie store cannot revoke a session

`CookieSessionStore.destroy()` has no server record to delete. A previously
issued seal can remain readable until its own expiry (default 24 hours) or
until its sealing key is retired. If the refresh grant remains active,
the proxy can rotate tokens and issue a new seal. **Access token expiry
alone does not end the session.** Conversely, upstream revocation can make
the API reject the bearer before the seal expires. Use Valkey when sign-out
must invalidate outstanding references at the BFF.

## Example Implementations

The [minimal app](https://github.com/bc-solutions-coder/wallow/tree/main/apps/minimal-app)
mounts the full SDK in `src/routes/bff/$.ts` and `src/routes/api/$.ts`
and calls `logout()` in `src/routes/index.tsx`. For another framework, use
the same [browser contract](#bff-initiated-logout). For example, this button
handler reports a failed logout without assuming the session ended.

```ts
import { logout } from "@bc-solutions-coder/sdk";

export async function signOut(showError: (message: string) => void) {
  try {
    await logout();
  } catch {
    showError("Sign-out could not be confirmed. Check your session and try again.");
  }
}
```

### Node.js / Express BFF

This Express 5 adapter shows just the logout route. Use the same `bff`
instance for the other SDK routes. The fixed URL comes from the app’s own
configuration. Keep every `Set-Cookie` header separate, including deletions
of chunked cookies.

```js
import { createWallowBffServer } from "@bc-solutions-coder/sdk/server";

const bff = createWallowBffServer();
const url = new URL("/bff/logout", process.env.OIDC_REDIRECT_URI);

app.all("/bff/logout", async (req, res) => {
  const headers = new Headers();
  for (const name of ["cookie", "x-csrf-token", "x-request-id"]) {
    const value = req.get(name);
    if (value) headers.set(name, value);
  }
  const request = new Request(url, { method: req.method, headers });
  const reply = await bff.handleBff(request);
  res.status(reply.status);
  for (const [name, value] of reply.headers) {
    if (name !== "set-cookie") res.set(name, value);
  }
  for (const cookie of reply.headers.getSetCookie()) res.append("Set-Cookie", cookie);
  res.end(Buffer.from(await reply.arrayBuffer()));
});
```

### ASP.NET Core BFF

For a native BFF, map a POST endpoint. This example assumes an application
with one host-only session cookie (`__Host-app`), a readable CSRF companion,
and `ILocalSessions` registered in dependency injection. Both cookies use
`Secure` and `Path=/`. The store validates the opaque reference, returns
`null` for an absent or expired session and propagates storage failures.
`LogoutUrl` is built server-side from the trusted public issuer, registered
post-logout URL and ID token hint. Never accept that destination from a form.

```csharp
using System.Security.Cryptography;
using System.Text;

app.MapPost("/bff/logout", async Task<IResult> (HttpContext context, ILocalSessions sessions) =>
{
    const string cookie = "__Host-app";
    var request = context.Request;
    var response = context.Response;
    var session = await sessions.ReadAsync(request.Cookies[cookie]);

    if (session is not null)
    {
        var token = request.Headers["x-csrf-token"].ToString();
        if (string.IsNullOrEmpty(session.CsrfToken) || string.IsNullOrEmpty(token) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(session.CsrfToken), Encoding.UTF8.GetBytes(token)))
        {
            return Results.Problem(statusCode: 403,
                extensions: new Dictionary<string, object?> { ["code"] = "Bff.CsrfInvalid" });
        }
        await sessions.DestroyAsync(session.Id);
    }

    var options = new CookieOptions { Path = "/", Secure = true };
    response.Cookies.Delete(cookie, options);
    response.Cookies.Delete(cookie + "-csrf", options);
    response.Headers.CacheControl = "no-store";
    if (session is null) return Results.NoContent();
    return Results.Json(new { logoutUrl = session.LogoutUrl });
}).AllowAnonymous();

record LocalSession(string Id, string? CsrfToken, Uri LogoutUrl);

interface ILocalSessions
{
    Task<LocalSession?> ReadAsync(string? reference);
    Task DestroyAsync(string id);
}
```

`AllowAnonymous` lets the route handle an absent session itself. Keep the
session-bound CSRF check for every live session. Ensure the host returns
`405` with `Allow: POST` for other methods. This example covers local
sign-out only. Configure the OIDC flow, API proxy and logout notification
receivers separately.

## Endpoint Reference

| BFF endpoint | Method | Purpose |
|--------------|--------|---------|
| `/bff/login` | GET | Start browser authorization |
| `/bff/callback` | GET | Exchange the authorization code |
| `/bff/user` | GET | Read cached identity and CSRF token |
| `/bff/logout` | POST | End the app session and return an issuer URL if signed in |
| `/bff/frontchannel-logout` | GET | Receive an issuer iframe with `iss` and `sid` |
| `/bff/backchannel-logout` | POST | Receive a signed logout notification |

The issuer serves `/connect/authorize` and `/connect/logout` for browser
navigation. The BFF uses the discovered `/connect/token` and
`/connect/userinfo` endpoints for server calls. See the
[origin contract](#the-issuer-and-origin-contract).

## Troubleshooting

| Symptom                               | Likely Cause                                                        | Fix                                                                      |
| ------------------------------------- | ------------------------------------------------------------------- | ------------------------------------------------------------------------ |
| `invalid_client` on token exchange    | Client ID or secret mismatch                       | Check both values against the active registration                |
| `invalid_grant` on token exchange     | `code_verifier` mismatch or code already used                       | Generate a fresh `code_verifier` per login attempt; codes are single-use |
| `invalid_grant` on token refresh      | Refresh token revoked or expired                                    | Clear the session and redirect the user to login                         |
| Consent screen appears on every login | Requesting scopes outside the stored consent, sending `prompt=consent`, or the user withdrew consent in settings | Consent is remembered per (user, client, scopes): keep the requested scope set stable, drop `prompt=consent` unless re-confirmation is intended, and expect the screen once after a withdrawal |
| Session cookie not sent to BFF        | `SameSite=Strict` blocking cross-site redirect                      | Use the SDK default `Lax` for session cookies when the first page after a cross-site redirect needs the session. Login transaction cookies always use `Lax`. |
| Redirect URI mismatch                 | Registered URI does not exactly match `redirect_uri` in the request | Update the registered redirect URI in the Wallow dashboard to match      |
| Authorize URL 404s before the login form appears | Issuer origin (or its path prefix) does not match what the API advertises | See [The Issuer and Origin Contract](#the-issuer-and-origin-contract)   |
| Callback always 400s, no session is created | Login-transaction cookie was not returned — usually a `form_post` response mode or an iframed flow | Keep the callback a top-level GET redirect; see [The Callback Must Stay a Top-Level GET Redirect](#the-callback-must-stay-a-top-level-get-redirect) |
| Redirect URIs come back `http://` behind an HTTPS proxy | Ingress is not sending `X-Forwarded-Proto: https` | See [What the BFF requires from your ingress](#what-the-bff-requires-from-your-ingress) |
