# Authorization Guide

Wallow uses role-based access control (RBAC) with permission expansion. ASP.NET Core Identity with OpenIddict manages authentication; the API expands roles into granular permissions at request time.

**A role is granted by an organization, not by the platform.** One person has one identity and a membership in each organization they belong to, and their roles hang off that membership — so the same person can be `admin` in one organization and `user` in another. Which set applies is decided when a token is issued, from the organization the OIDC client is bound to; `IMembershipRoleResolver` resolves it and only an **active** membership counts.

---

## How It Works

1. Wallow resolves [organization context](authentication.md#organization-context)
   during authorization. Only active memberships supply tenant roles. A
   first-party sign-in can yield an organization-less token. Such a token can
   reach actions marked `[AllowWithoutOrganization]`, including the caller’s profile.
2. `TenantResolutionMiddleware` resolves the tenant for the request.
3. `PermissionExpansionMiddleware` adds `permission` claims to the request identity
   using the [client and scope rules below](#service-account-permissions).
4. `[HasPermission]` checks the required permission. Selecting a tenant alone
   grants no permission there.

## Adding Permissions to Routes

### Step 1: Choose or Add a Permission

Permissions are defined as string constants in:

```
api/src/Shared/Wallow.Shared.Kernel/Identity/Authorization/PermissionType.cs
```

**Naming convention**: `{Domain}{Action}` — e.g., `InquiriesRead`, `InquiriesWrite`, `WebhooksManage`.

### Step 2: Map Permission to Roles

Edit the role-to-permission mapping in:

```
api/src/Shared/Wallow.Shared.Kernel/Identity/Authorization/RolePermissionMapping.cs
```

The mapping uses a `FrozenDictionary<string, string[]>` keyed by role name (case-insensitive). Each role maps to an explicit array of `PermissionType` constants.

### Step 3: Apply to Controller or Action

Add the `[HasPermission]` attribute:

```csharp
using Wallow.Shared.Kernel.Identity.Authorization;

[ApiController]
[Route("v{version:apiVersion}/inquiries")]
[Authorize]
public partial class InquiriesController : ControllerBase
{
    [HttpGet]
    [HasPermission(PermissionType.InquiriesRead)]
    public async Task<IActionResult> GetAll([FromQuery] string? status, CancellationToken cancellationToken) { /* ... */ }

    [HttpPost]
    [HasPermission(PermissionType.InquiriesWrite)]
    public async Task<IActionResult> Submit([FromBody] SubmitInquiryRequest request, CancellationToken cancellationToken) { /* ... */ }
}
```

The version segment is substituted from the default API version, so these actions are served at
`/v1/inquiries`. Routes carry no `api/` prefix.

You can apply `[HasPermission]` at the controller level (all actions) or individual action level.

### Step 4: Add Project Reference (if needed)

`HasPermissionAttribute` and `PermissionType` both live in `Wallow.Shared.Kernel`, which all modules already reference. No additional project references are needed.

---

## Adding New Roles

### Step 1: Define the Role

Register the role in `api/src/Modules/Identity/Wallow.Identity/Data/DefaultRoleSeeder.cs`
and run the Identity seed process. `RolesController` exposes read-only catalog
and permission lookups at `GET /v1/identity/roles` and
`GET /v1/identity/roles/{roleName}/permissions`. Both require `RolesRead`.

### Step 2: Map Permissions to the Role

Add the role to `RolePermissionMapping.cs` with an explicit array of `PermissionType` constants.

### Step 3: Assign the Role in an Organization

`UsersController` assigns and removes roles through `IUserManagementService`,
passing the user ID, resolved organization ID, role name, actor ID and cancellation
token. The actions require `RolesUpdate` and operate on an organization membership.

## Service Account Permissions

`PermissionExpansionMiddleware` selects its expansion path from the authenticated
principal. It checks the client ID prefix case-sensitively.

| Identity | Source of permissions within the token’s organization |
|----------|-----------------------------------------------------|
| `sa-` or `app-` client ID, or `api_key` authentication | Mapped scopes only, including when an `app-` client signed in a user |
| Other user token | Membership roles plus mapped scopes |

A missing token organization or an override to another organization suppresses
both role and scope expansion. The `is_global_admin` claim adds the admin
permission set independently. The `is_operator` claim alone adds no permissions.

`ScopePermissionMapper.cs` maps each recognized scope to **one permission**.
Check this mapping and the target action before requesting scopes. The names
are case-sensitive and imply no other grants.

| Domain | `.read` | `.write` | `.manage` |
|--------|---------|----------|-----------|
| `users` | `UsersRead` | `UsersUpdate` | `UsersDelete` |
| `roles` | `RolesRead` | `RolesUpdate` | `RolesDelete` |
| `organizations` | `OrganizationsRead` | `OrganizationsUpdate` | `OrganizationsManageMembers` |

For example, `users.write` cannot grant `UsersCreate`, and no mapped scope
grants `OrganizationsDelete`. `GET /v1/identity/users/me` needs authentication
only. Listing users requires `UsersRead`. The set of scopes an organization can
grant at registration may be smaller than the mapper’s full set.

## Quick Reference

### Files to Edit

| Task | File |
|------|------|
| Add permission | `Shared/Wallow.Shared.Kernel/Identity/Authorization/PermissionType.cs` |
| Map permission to role | `Shared/Wallow.Shared.Kernel/Identity/Authorization/RolePermissionMapping.cs` |
| Map scope to permission | `Shared/Wallow.Shared.Kernel/Identity/Authorization/ScopePermissionMapper.cs` |
| Apply to route | Your controller with `[HasPermission(...)]` |

### Existing Roles

Every role below is held **within one organization**. The same catalog is used everywhere; who
holds which entry is a property of the membership, not of the user.

| Role | Description |
|------|-------------|
| `admin` | Explicit admin grants in `RolePermissionMapping.cs` |
| `manager` | User and organization read, membership and client management, scope read, API key CRUD, configuration management, inquiries read |
| `user` | Organization and notification read, email preferences, storage read/write, API key read/create, inquiries write |

Use `RolePermissionMapping.cs` for the exact grants and `PermissionType.cs` for
their string values.

## Multi-Tenancy Authorization

Wallow uses JWT claims for multi-tenancy. The `TenantResolutionMiddleware` extracts the tenant ID from Wallow’s organization claims (via `ClaimsPrincipalExtensions.GetTenantId()`) and populates `ITenantContext`.

### How Tenant Resolution Works

```
JWT with tenant claims
        │
        ▼
┌─────────────────────────────────────┐
│ TenantResolutionMiddleware          │
│ - Reads tenant ID/name from claims  │
│ - Sets ITenantContext via setter    │
└─────────────────────────────────────┘
        │
        ▼
┌─────────────────────────────────────┐
│ EF Core Global Query Filters        │
│ - Automatically filter by TenantId  │
└─────────────────────────────────────┘
```

### Admin Tenant Override

Only callers whose token carries the non-assignable `is_global_admin` claim or the `is_operator` platform-operator claim (`ClaimsPrincipalExtensions.IsGlobalAdmin()` / `IsOperator()`) can switch tenant context using the `X-Tenant-Id` header:

```bash
curl -H "Authorization: Bearer $TOKEN" \
     -H "X-Tenant-Id: 550e8400-e29b-41d4-a716-446655440000" \
     http://localhost:5001/v1/inquiries
```

Only the two platform claims above enable the override. A tenant `admin` role
or a client ID prefix is insufficient. The example selects a tenant, and
`InquiriesRead` still applies. The global-admin grant can satisfy that check
across tenants.

## MFA Lockout

MFA lockout is a separate mechanism from ASP.NET Core Identity's password lockout. Both can be active simultaneously — they protect different authentication stages.

### How It Works

```
MFA code submitted
        │
        ▼
┌─────────────────────────────────────────┐
│ Check IsMfaLockedOut()                  │
│ - Active lockout? → 423 immediately     │
└─────────────────────────────────────────┘
        │ Not locked out
        ▼
┌─────────────────────────────────────────┐
│ Validate TOTP / backup code             │
│ - Valid? → complete login, reset count  │
│ - Invalid? → RecordFailure()            │
└─────────────────────────────────────────┘
        │ Invalid
        ▼
┌─────────────────────────────────────────┐
│ IMfaLockoutService.RecordFailureAsync() │
│ - Increment MfaFailedAttempts           │
│ - On 5th failure: lock + escalate       │
└─────────────────────────────────────────┘
```

### Lockout Thresholds and Durations

A lockout triggers after **5 consecutive failed MFA attempts**. `WallowUser.RecordMfaFailure` computes the duration as `15 * 2^MfaLockoutCount` minutes, so each subsequent lockout doubles until it hits the 24-hour cap on the eighth:

| Lockout # | Duration |
|-----------|----------|
| 1st | 15 minutes |
| 2nd | 30 minutes |
| 3rd | 1 hour |
| 4th | 2 hours |
| 5th | 4 hours |
| 6th | 8 hours |
| 7th | 16 hours |
| 8th+ | 24 hours (the cap; the doubling would give 32 hours) |

`MfaLockoutCount` tracks escalation. `AccountController` calls
`MfaLockoutService.ResetAsync` after successful MFA verification. That reset
also clears the escalation counter.

### Error Response

`AccountController` returns **423 Locked** with Problem Details `code`
`Mfa.LockedOut` and publishes `UserMfaLockedOutEvent`. Show a generic retry
message. The response does not include an unlock time.

### Relationship to Password Lockout

ASP.NET Core Identity's built-in password lockout (failed `SignInManager.CheckPasswordSignInAsync` calls) operates independently of MFA lockout:

- **Password lockout** triggers during the password step and uses Identity's `LockoutEnd` / `AccessFailedCount` fields.
- **MFA lockout** triggers during the MFA step and uses `MfaLockoutEnd` / `MfaFailedAttempts` fields on `WallowUser`.

A user could be subject to both simultaneously. The admin clear-lockout endpoint (below) resets **both**.

### Admin Clear-Lockout Endpoint

`MfaController.AdminClearLockout` resets password failures and lockout, calls
`MfaLockoutService.ResetAsync` and records the actor in
`UserMfaLockoutClearedEvent`. Check the controller’s authorization metadata
when reviewing access. The route name alone does not establish a role policy.

## Access Token Format

`IdentityInfrastructureExtensions.cs` disables OpenIddict access token
encryption. Access tokens are signed JWTs. Anyone holding one can read its
claims, so omit secrets and keep live tokens out of logs and third-party
decoders. Authorization codes and refresh tokens remain encrypted. See
[Key Rotation](../operations/key-rotation.md).

The API uses local OpenIddict validation, checks the `wallow-api` audience and
enables token-entry validation against the store. A valid signature alone
does not establish that a token is still active. See
[ADR 0001](../adr/0001-identity-behind-the-oidc-seam.md).

## Middleware Pipeline Order

The authorization middleware must be registered in the correct order in `Program.cs`:

```
1. UseAuthentication()           - OpenIddict JWT validation
2. TenantResolutionMiddleware    - Reads tenant claims → ITenantContext
3. PermissionExpansionMiddleware - Expands roles/scopes → permission claims
4. UseAuthorization()            - Enforces [HasPermission] attributes
```

**Warning**: Reordering these middlewares will break authorization. `PermissionExpansionMiddleware` requires an authenticated user to have claims to expand.

---

## Authorization in the Frontend

The API is the only enforcement point. The browser helpers exist to decide what to *render*, and they
are deliberately built to answer the same way the server does — a control the UI shows but the next
request refuses is a broken screen.

`@bc-solutions-coder/auth` is the single import site for both:

| Helper | Reads | Comparison |
|--------|-------|-----------|
| `hasRole(user, role)` | `CurrentUser.roles` | case-**IN**sensitive |
| `hasPermission(user, permission)` | `CurrentUser.permissions` | case-**SENSITIVE** |
| `isAdmin(user)` | `CurrentUser.roles` | `hasRole(user, "admin")`, named |

The asymmetry is not an oversight — it mirrors this document:

- **Roles** are compared case-insensitively because `ClaimsPrincipalExtensions.GetRoles()`
  deduplicates with `StringComparer.OrdinalIgnoreCase`.
- **Permissions** are compared case-sensitively because `PermissionAuthorizationHandler` decides with
  a plain ordinal `permissions.Contains(requirement.Permission)`.

The user itself comes from `useCurrentUser(client)`, or from `ensureCurrentUser({ queryClient, client })`
in a route's `beforeLoad`. Check `packages/auth/src/index.ts` for the exported helpers.

---

## Troubleshooting

**403 Forbidden but user has the role**
- Check the user holds that role in the organization the token names — decode the token and compare its `role` claims against its `org_id`; a role held in another organization is invisible here
- Check the membership is active; a pending one grants nothing
- Check `RolePermissionMapping` includes the permission for that role
- Verify the role name matches (comparison is case-insensitive)
- Check which client issued the request. An `app-` client uses mapped scopes even when roles are visible.

**Permission not being checked**
- Ensure `[Authorize]` is on the controller (authentication required first)
- Verify `[HasPermission]` attribute is applied
- `HasPermissionAttribute` is in `Wallow.Shared.Kernel` — all modules reference this already

**Service account getting 403**
- Verify the scope is in the token
- Check `ScopePermissionMapper.MapScopeToPermission` includes the mapping
- Confirm the client ID prefix is correct (`sa-` or `app-`)

**A control renders but the request is refused**
- Check the casing: `hasPermission` is case-sensitive and must match the `PermissionType` constant exactly
- Check the current-user API response for effective permissions. The middleware expands roles and scopes at request time.

---

## Related Documentation

- [Authentication](authentication.md) — how the token the permissions ride on is issued
- [Module Creation](module-creation.md) — adding a permission-guarded controller to a new module
- [Service Accounts](../api/service-accounts.md) — scopes and the machine-to-machine path
- [Browser authorization helpers](https://github.com/bc-solutions-coder/wallow/blob/main/packages/auth/README.md) — `hasRole` and `hasPermission`
