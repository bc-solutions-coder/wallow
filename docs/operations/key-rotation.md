# Key rotation

First identify the affected key. Changing a password in
`docker/.env.production` cannot re-encrypt an existing certificate file.
Ingress TLS certificates have a separate lifecycle.

## The key inventory

| Key | Location in production | Impact |
| --- | --- | --- |
| OpenIddict signing | `/app/certs/signing.pfx` and `OPENIDDICT_SIGNING_CERT_PASSWORD` | Signs tokens. Validators using only the new public key reject signatures made with the old one. |
| OpenIddict encryption | `/app/certs/encryption.pfx` and `OPENIDDICT_ENCRYPTION_CERT_PASSWORD` | Protects refresh tokens and authorization codes. Old encrypted material may become unusable. Access tokens are [unencrypted](../architecture/authorization.md#access-token-format). |
| ASP.NET Data Protection | `DataProtection-Keys` in Valkey | Seals identity and antiforgery cookies. ASP.NET rotates keys automatically and retains older keys to read existing cookies. Preserve the key ring. |
| Web BFF cookie sealing | `BFF_COOKIE_PASSWORD` and optional `BFF_COOKIE_PASSWORDS` mapped to `COOKIE_PASSWORD` and `COOKIE_PASSWORDS` | Follow the [overlapping cookie key procedure](../integrations/bff-pattern.md#rotating-the-cookie-password) for planned rotation. Removing an active key can end sessions. |

In production the [API entrypoint](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Wallow.Api/entrypoint.sh)
generates missing PKCS#12 files as separate self-signed RSA certificates
(2048 bits, 3650 days). Compose mounts `api_certs` at `/app/certs`.
[Identity registration](https://github.com/bc-solutions-coder/wallow/blob/main/api/src/Modules/Identity/Wallow.Identity.Infrastructure/Extensions/IdentityInfrastructureExtensions.cs)
loads one certificate per role outside Development. Development uses OpenIddict
development certificates.

## Planned rotation of one certificate

There is no configured overlap period for OpenIddict certificates. Schedule
an interruption and warn clients that they may need to sign in again.
Some validators may keep accepting the old key or reject the new key until
their JWKS cache refreshes. A surviving identity cookie can help with SSO,
but refresh and reauthentication depend on client and session state.

1. Verify the Docker endpoint, deployment directory, `COMPOSE_PROJECT_NAME`,
   `./wallow status` and current image. Inspect the running API's mounts,
   limiting output to mount names and destinations. Confirm that
   `/app/certs` is the expected `<project>_api_certs`. Check every replica.
   Record the role, current public certificate fingerprint and signing key IDs.
2. Prepare **only the affected role** as a password-protected PKCS#12 bundle
   in a restricted workspace. Validate the private key, key usage, validity
   interval, fingerprint and password offline. Use a secure prompt or secret
   store. Keep passwords and private material out of command arguments and
   logs. For a password-only change re-export the same key and certificate.
3. Drain traffic and issuance. Take a [verified offline backup](deployment.md#confirm-the-target-and-take-a-backup)
   including the original volume and matching environment file. `./wallow backup`
   restarts running containers. Stop every API replica again before replacing
   files. Keep writers stopped and block automatic restarts during the change.
4. With the verified target still offline, stage the replacement alongside
   the selected file in that volume. Set owner `1654:1654` for the bundled API
   and mode `0600`. Atomically replace only the selected filename. Preserve
   the other certificate. If the password changed, update only its matching
   environment variable. All replicas need the identical certificate pair
   and corresponding passwords before restart.
5. Recreate the API containers at the original version to load updated
   environment values. For the bundled single API in a clean deployment shell,
   run from the same deployment root after confirming the pinned `VERSION`
   in `docker/.env.production` and clearing unrelated Compose overrides.

   ```bash
   docker compose --env-file docker/.env.production -f docker/docker-compose.production.yml \
     up -d --no-deps --no-build --pull never --force-recreate wallow-api
   ./wallow status
   ```

6. Check API readiness and the certificate fingerprints on each replica.
   Request `/.well-known/openid-configuration` under `AUTH_PUBLIC_URL`,
   verify the issuer and follow its trusted `jwks_uri`. A signing key
   replacement should publish the new key ID. Encryption-only rotation
   should leave the signing IDs intact. Test a new login, protected call,
   refresh and logout with a representative client before reopening traffic.
   Check other relying parties for stale JWKS caches.

**Failed planned change.** Keep traffic drained. Stop all API replicas,
restore the original file and its matching password from the protected
backup and recreate the same API version. Repeat the checks. Tokens issued
during the change may need replacement. An image rollback alone leaves the
changed volume in place.

## Suspected compromise

Contain access and replace the affected material promptly. Do not restore a
compromised key or keep it valid for convenience. Coordinate cache eviction
with relying parties, revoke affected grants and sessions, rotate exposed
secrets and investigate [audit events](audit-events.md) and access to backups.
A cached public key may still validate forged signatures after a server change.
