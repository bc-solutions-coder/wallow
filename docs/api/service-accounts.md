# Service Accounts

Service accounts provide programmatic access to the Wallow API for server-to-server integrations. They use the OAuth2 client credentials flow, unlike user authentication which requires browser-based OIDC login.

Use service accounts for automated systems, background jobs, external integrations, and custom tooling that needs to read or write data.

Both interactive and service access tokens default to 15 minutes
(`OpenIddict:AccessTokenLifetimeMinutes`). A service account gets a new
access token with its client credentials. It has no browser session or
refresh token.

## Getting Started

### 1. Register a service account

A service account is one of an organization's **clients**, registered on the same route as a
developer application with `kind: "service-account"`. The caller needs `OrganizationClientsManage`
in that organization — an organization admin has it through their role. The wallow-web
organization page offers the same registration as a three-step form (Basics → Scopes → Review) and shows the
env block below when it completes.

```http
POST /v1/identity/organizations/{orgId}/clients
Authorization: Bearer <user-token>
Content-Type: application/json

{
  "kind": "service-account",
  "name": "Nightly sync",
  "redirectUris": [],
  "postLogoutRedirectUris": [],
  "scopes": ["organizations.read", "inquiries.read"]
}
```

Selected fields from the `201 Created` response

```json
{
  "client": {
    "clientId": "sa-acme-nightly-sync",
    "name": "Nightly sync",
    "kind": "service-account",
    "status": "active",
    "redirectUris": [],
    "postLogoutRedirectUris": [],
    "scopes": ["organizations.read", "inquiries.read"],
    "createdByUserId": "6f1c…",
    "createdAt": "2026-08-30T00:00:00Z"
  },
  "clientSecret": "<one-time-secret>",
  "issuer": "https://auth.example.com/auth",
  "apiBaseUrl": "https://api.example.com"
}
```

The secret is shown once. The client id is derived as `sa-<organization>-<name>`, and the URI
fields are ignored for a service account: it can only use the `client_credentials` grant, so it
has no redirect. Scopes follow one rule for both client kinds: any scope in the catalog may be
granted except a platform-only one, which is never grantable on the org-scoped surface.

Registration binds the client to the organization, so every token it obtains carries that
organization's `org_id` and is tenant-scoped exactly like an interactive user's.

### 2. Configure the SDK

The response maps onto the env block `createServiceClient()` reads
(see [TypeScript SDK](../integrations/typescript-sdk.md#service-accounts-createserviceclient)):

```dotenv
OIDC_ISSUER=https://auth.example.com/auth
OIDC_SERVICE_CLIENT_ID=sa-acme-nightly-sync
OIDC_SERVICE_CLIENT_SECRET=<one-time-secret>
OIDC_SERVICE_SCOPES=organizations.read inquiries.read
BFF_API_BASE_URL=https://api.example.com
```

### 3. Request an Access Token

Without the SDK, read `token_endpoint` from discovery using the
[server-reachable metadata URL](../integrations/bff-pattern.md#the-issuer-and-origin-contract).
The API base URL alone does not determine that endpoint. Set `TOKEN_ENDPOINT`
to the discovered URL and load the credentials into your environment.

```bash
curl -X POST "$TOKEN_ENDPOINT" \
  -H "Content-Type: application/x-www-form-urlencoded" \
  --data-urlencode "client_id=$OIDC_SERVICE_CLIENT_ID" \
  --data-urlencode "client_secret=$OIDC_SERVICE_CLIENT_SECRET" \
  -d "grant_type=client_credentials" \
  --data-urlencode "scope=$OIDC_SERVICE_SCOPES"
```

The access token's `sub` and `azp` are the client id, `org_id` is the organization the client was
registered for, and `scope` is the granted subset of what was requested.

### 4. Call the API

Use the access token in the `Authorization` header:

```bash
curl -X GET https://api.example.com/v1/identity/organizations \
  -H "Authorization: Bearer <access-token>"
```

Use `expires_in` from the token response. The SDK caches tokens locally or
in Valkey, renews 30 seconds before expiry, and obtains a fresh token for
one replay after a `401`. See `packages/sdk/src/server/service.ts`.

---

## API Reference

Service accounts and developer applications share the organization-scoped clients surface, one
permission (`OrganizationClientsManage`) and one record. `{clientId}` is the `clientId` returned at
registration, e.g. `sa-acme-nightly-sync`.

| Method | Route | Purpose |
|--------|-------|---------|
| `GET` | `/v1/identity/organizations/{orgId}/clients` | List the organization's clients; `kind` tells them apart |
| `POST` | `/v1/identity/organizations/{orgId}/clients` | Register an application or a service account |
| `GET` | `/v1/identity/organizations/{orgId}/clients/{clientId}` | Get one client |
| `PATCH` | `/v1/identity/organizations/{orgId}/clients/{clientId}` | Update scopes (and, for an application, URIs and refresh-token lifetime) |
| `DELETE` | `/v1/identity/organizations/{orgId}/clients/{clientId}` | Delete the client; its tokens stop validating |
| `POST` | `/v1/identity/organizations/{orgId}/clients/{clientId}/rotate-secret` | Issue a new secret (shown once); body `{ "revokeActiveTokens": true }` also ends every token the client holds |
| `GET` | `/v1/identity/scopes` | List the scope catalog (`ScopeRead`); `platformOnly` scopes cannot be granted here |

`PATCH` takes the same `redirectUris`, `postLogoutRedirectUris`, `backchannelLogoutUri` and
`scopes` fields as registration, minus `kind` and `name`, which are immutable, plus an optional
`refreshTokenLifetime` (seconds, 60–31,536,000; `null` or absent keeps the current value, and a
change applies to new logins only). For a service account only `scopes` matters — it uses the
`client_credentials` grant and holds no refresh tokens, so it has no lifetime either.

### Pre-registered service accounts

The seeder (`api/seed.json`) can define a service account for a deployment: a client whose id
starts with `sa-` gets the `client_credentials` grant, and its `tenantName` names the organization
the tokens are bound to. The dev/e2e seed defines `sa-wallow-nightly-sync` in the `Wallow`
organization for exactly this.

---

## Available Scopes

Use `GET /v1/identity/scopes` to check the deployed catalog. A catalog
default does not grant a client permission. Grant and request the scopes
the job requires. The table below follows `ScopePermissionMapper.cs` and
the platform-only flags in `api/seed.json`.

| Scope | Mapped permission | Organization can grant in the default catalog |
|-------|-------------------|-----------------------------------------------|
| `users.read` | `UsersRead` | Yes |
| `users.write` | `UsersUpdate` | Yes |
| `users.manage` | `UsersDelete` | No |
| `roles.read` | `RolesRead` | Yes |
| `roles.write` | `RolesUpdate` | Yes |
| `roles.manage` | `RolesDelete` | Yes |
| `organizations.read` | `OrganizationsRead` | Yes |
| `organizations.write` | `OrganizationsUpdate` | Yes |
| `organizations.manage` | `OrganizationsManageMembers` | Yes |
| `apikeys.read` | `ApiKeysRead` | Yes |
| `apikeys.write` | `ApiKeysUpdate` | Yes |
| `apikeys.manage` | `ApiKeyManage` | Yes |
| `storage.read` | `StorageRead` | Yes |
| `storage.write` | `StorageWrite` | Yes |
| `notifications.read` | `NotificationRead` | Yes |
| `notifications.write` | `NotificationsWrite` | Yes |
| `configuration.read` | `ConfigurationRead` | Yes |
| `configuration.manage` | `ConfigurationManage` | No |
| `inquiries.read` | `InquiriesRead` | Yes |
| `inquiries.write` | `InquiriesWrite` | Yes |
| `webhooks.manage` | `WebhooksManage` | No |

Each mapping is independent. For example, `users.write` permits updates
through actions requiring `UsersUpdate`. It cannot grant `UsersCreate`.
`organizations.manage` grants membership management. No mapped scope grants
`OrganizationsDelete`. An action can impose additional requirements.

`TokenController` sets `org_id` from the registered application’s tenant.
A client gets `is_operator` only when provisioned with the operator property.
A `sa-` prefix selects scope expansion without enabling tenant overrides.
See [tenant resolution](../architecture/authorization.md#admin-tenant-override).

## Best Practices

- Store credentials server-side in a secret manager. Keep secrets and tokens
  out of logs, browser bundles and source control.
- Coordinate secret rotation with deployment. The previous secret stops
  working when the new one is issued. Update consumers immediately and
  use `revokeActiveTokens` if outstanding access tokens must be invalidated.

## Error Responses

| Signal | Action |
|--------|--------|
| Token endpoint `invalid_client` | Check the registered client ID, current secret and client status before retrying. |
| API `401` | Verify issuer and audience, then obtain a new grant if needed. Avoid an unbounded retry loop. |
| API `403` | Check tenant, registered and requested scopes, permission mapping and action-specific requirements. |
| `429` | Respect `Retry-After` where supplied. |

## Related Documentation

- [Authorization](../architecture/authorization.md) — the scope and permission model these scopes plug into
- [Authentication](../architecture/authentication.md) — the interactive OIDC path this credential replaces
- [BFF Pattern](../integrations/bff-pattern.md) — what an interactive frontend uses instead of a service account
- [TypeScript SDK](../integrations/typescript-sdk.md#service-accounts-createserviceclient) — `createServiceClient()` and the `OIDC_SERVICE_*` env block
- `api/src/Modules/Identity/README.md` — Identity also owns API keys for `X-Api-Key` authentication.
