# Authentication

Wallow Auth exchanges a short-lived sign-in ticket for the API’s Identity
cookie. This cookie lets Wallow resume authorization and recognize the user
across sign-ins. Each relying party later creates its own
[BFF session](../integrations/bff-pattern.md#session-management).

## API keys

For requests to the API, send the key in `X-Api-Key`. Keep it secret. Use a
single credential per request. A nonblank key combined with an `Authorization`
header or an already authenticated principal returns 401. Absent or blank keys
leave the existing principal unchanged.

After ASP.NET authentication and before normal tenant resolution,
[Identity middleware](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/Wallow.Identity/Authorization/ApiKeyAuthenticationMiddleware.cs)
looks up the key by its unique hash in PostgreSQL. It checks revocation and expiry
again when recording `last_used_at`. A valid key sets the user and organization
from the stored record. Only the key's granted scopes supply permissions.
Invalid, expired and revoked keys return 401.

The [management endpoints](../getting-started/configuration.md#api-keys)
require an organization and `ApiKeyManage`. Store the plaintext secret at
creation. Later reads return the prefix and metadata only.

## Why Tickets Exist

Auth submits credentials through its same-origin proxy with `fetch`. The API
returns a ticket in JSON on successful sign-in. A browser can accept an
`HttpOnly` cookie on a same-origin fetch, but following redirects inside fetch
leaves the current page in place. Auth navigates the browser to
`exchange-ticket` so the API can issue the cookie and return the browser
to the pending authorization request.

## Ticket Lifecycle

```
apps/wallow-auth (React)          Wallow.Api (AccountController)
─────────────────────────────     ──────────────────────────────────
POST /v1/identity/auth/login ───► Validate credentials
                             ◄─── Return { signInTicket: "<token>" }

Navigate browser to:
  /v1/identity/auth/exchange-ticket
  ?ticket=<token>
  &returnUrl=<url>
  &clientId=<id>             ───► 1. Decrypt + validate ticket
                                  2. SET NX ticket:used:{jti} in Valkey (90s TTL)
                                  3. If key already existed → reject (replay)
                                  4. SignInAsync → issue browser auth cookie
                             ◄─── 302 Redirect to returnUrl
```

### Creation

`AccountController.CreateSignInTicket` serializes the email, remember-me flag
and a new GUID (`Jti`) into `SignInTicketPayload`. Treat the resulting ticket
and the URL containing it as credentials. Keep them out of logs.

### Data Protection

ASP.NET Core Data Protection protects the payload for 60 seconds with the
`SignInTicket` purpose and `ITimeLimitedDataProtector`. API instances share
the `DataProtection-Keys` key ring in Redis/Valkey, configured in
`IdentityInfrastructureExtensions.cs`.

### Exchange and Single-Use Enforcement

`AccountController.ExchangeTicket` validates the ticket before reserving
`ticket:used:{jti}` with an atomic set-if-absent in Valkey. The reservation
lasts 90 seconds, longer than the ticket. After the reservation succeeds, the
API finds the account, signs in with the requested persistence and redirects
to a local route or an allowed absolute origin. It falls back to `AuthUrl`.

| Condition | HTTP status | Problem Details `code` |
|-----------|-------------|------------------------|
| Invalid or expired ticket, or account no longer found | 401 | `Auth.TicketInvalid` |
| Valid ticket whose ID is already reserved | 401 | `Auth.TicketAlreadyUsed` |

These codes come from `IdentityErrors.cs`. Start a new sign-in after either
failure. An expired ticket fails validation before the replay check.

## When Tickets Are Issued

Every `CreateSignInTicket` call site in `AccountController` is listed below. Endpoints are relative to
the controller's `v{version:apiVersion}/identity/auth` route, so `POST /login` is served at
`/v1/identity/auth/login`.

| Scenario | Endpoint | Notes |
|----------|----------|-------|
| Password login, no MFA | `POST /login` | Standard flow |
| Password login, org MFA grace period active | `POST /login` | Ticket issued; enrollment banner shown |
| MFA challenge passed | `POST /mfa/verify` | Issued after TOTP or backup code verification |
| Magic link verified | `GET /passwordless/magic-link/verify` | Returns `{ succeeded, email, signInTicket }` |
| OTP verified | `POST /passwordless/otp/verify` | Returns `{ succeeded, email, signInTicket }` |

Passwordless verification uses the same exchange as password login. External
provider callbacks use a separate [browser redirect flow](../integrations/external-auth.md).

## Client-Side Exchange (React)

After receiving a successful login response containing a ticket, the login screen builds the exchange URL through the SDK and assigns `globalThis.location.href` to it, forcing a full-page navigation:

```ts
import { buildExchangeTicketUrl } from "@bc-solutions-coder/sdk";

const SAME_ORIGIN_BASE: string = BASE_PATH;

if (result.signInTicket) {
  globalThis.location.href = buildExchangeTicketUrl(
    SAME_ORIGIN_BASE,
    result.signInTicket,
    returnUrl,
    clientId,
  );
  return;
}
```

The fourth argument is optional. Passing it scopes the endpoint's `returnUrl` allow-list check to that
client; a nullish or blank value omits the query parameter. `MfaChallengeForm.tsx` passes its
`scopedClientId` here for exactly that reason.

The browser follows the redirect through Auth’s same-origin proxy. The MFA
challenge screen uses the same exchange after verification.

## Organization context

Once the cookie exists, the resumed OIDC authorization decides **which organization** the
issued token belongs to. There is one code path for every client:

| Client | Organization | Enrollment policy |
|--------|--------------|-------------------|
| Third-party, bound to an organization | The bound one. An `organization` parameter naming any other organization is `invalid_request`. | Always runs. |
| First-party, `organization=<guid>` passed | The hinted one. | Runs exactly as for a bound client. |
| First-party, no hint | The user's single membership, or **none** when they hold several or zero. | Not run; the org-less token reaches only `[AllowWithoutOrganization]` endpoints. |

When the policy refuses a user on a bound client — pending, suspended, denied, or not a member —
the transaction ends at the RP's `redirect_uri` with `error=access_denied` and
`error_description` ∈ `membership_pending | membership_suspended | membership_denied |
not_a_member`; a pending outcome still records the membership request. Only an unverified email
stays on the auth host, because that is the user's to fix, not the RP's.

Each organization-scoped sign-in links its tokens to an OpenIddict authorization that records the organization
(`org_id` in the authorization's properties): a permanent consent authorization for a
third-party client, an ad-hoc one for a first-party sign-in with an organization. Revoking a
membership therefore revokes the tokens that named that organization — whichever client issued
them — alongside the bound-client tokens.

Switching organization is a fresh authorization with the hint: the SDK's
`loginRedirect(returnTo, { organization })` builds the link, the SSO cookie makes the
re-authorize silent, and wallow-web's *My organizations* page is the picker. The auth host has
none.

---

## Key Files

| File | Role |
|------|------|
| `api/src/Modules/Identity/Wallow.Identity/AccountController.cs` | `CreateSignInTicket` and `ValidateSignInTicket` |
| `api/src/Modules/Identity/Wallow.Identity/Features/Account/ExchangeTicket/AccountController.ExchangeTicket.cs` | `ExchangeTicket` endpoint |
| `apps/wallow-auth/src/features/login/components/LoginScreen.tsx` | Ticket exchange navigation logic |
| `apps/wallow-auth/src/features/mfa-challenge/components/MfaChallengeForm.tsx` | Ticket exchange after MFA verification |
| `apps/wallow-auth/src/features/login/auth-result.ts` | Parses the `signInTicket` field from the login response |
| `apps/wallow-auth/src/features/login/magic-link-result.ts`, `otp-result.ts` | The passwordless equivalents |

---

## Related Documentation

- [Authorization](authorization.md) — what the cookie's claims are allowed to do
- [Caching](caching.md) — the Valkey instance the replay guard writes to
- [BFF Pattern](../integrations/bff-pattern.md) — how a frontend consumes the session
- [External Auth](../integrations/external-auth.md) — the OAuth provider flows that skip the ticket
