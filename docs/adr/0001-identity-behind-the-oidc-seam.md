# ADR 0001: Identity stays in-process, behind the OIDC seam

**Status:** accepted — 2026-08-29

## Context

Wallow is a fork-first modular monolith whose Identity module embeds OpenIddict 7 as a full
OpenID Provider: `/connect/authorize`, `/connect/token`, `/connect/userinfo`,
`/connect/logout`, discovery, and JWKS, with mandatory PKCE and a consent flow. External,
cross-domain clients are served the same way internal apps are — via the standard OIDC
redirect flow, with each relying party running its own confidential-client BFF (see
[the original research](https://github.com/bc-solutions-coder/wallow/blob/6e1d5f164494ad9e87b083320f109a30459c9621/docs/plans/2026-08-29/1254-external-idp-research.md)).

The question arose whether to extract Identity into a separate application now, "for a
scalable future," so the platform would merely receive and verify tokens issued elsewhere.

Extracting Identity would add a separate deployment, persistence boundary and
development stack to every fork. OIDC already gives relying parties a public
protocol for sign-in. That leaves the choice of where to run the provider open.

## Decision

Keep Identity in the monolith. Preserve the boundary between issuing credentials,
validating them and consuming the resulting identity.

1. Relying parties use OIDC authorization code with PKCE. Other modules use the
   authenticated principal or a documented contract. They must not mint sessions
   through internal Identity services.
2. Identity owns its persistence. Other modules must not read its tables or depend
   on its EF model.
3. Prefer claims, scopes and explicit public contracts for cross-module needs.
   Keep provider-specific code in Identity and its sign-in UI.

## Consequences

**Current implementation.** Web and the minimal example are relying parties.
Auth is Wallow’s sign-in UI and proxy. The API hosts both the provider and the
resource server. In `IdentityInfrastructureExtensions.cs`, OpenIddict validation
uses `UseLocalServer()`, expects the `wallow-api` audience and enables
`EnableTokenEntryValidation()`. The API checks token state in the local store
so revoked access tokens can be rejected before expiry. Validating a JWT signature
against published keys alone cannot provide that revocation check.

**Changing the provider.** A move to another host or provider would require
an explicit validation and revocation strategy. Check discovery, issuer, audience,
client registrations, organization and role claims, scope mappings, enrollment
and logout notifications. Test the sign-in UI and clients against that contract.
An issuer URL change alone would leave these dependencies unresolved.

See [Authorization](../architecture/authorization.md) for permission expansion
and the [BFF guide](../integrations/bff-pattern.md) for session handling.
