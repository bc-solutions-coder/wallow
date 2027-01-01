# Provision a native push revision

Keep managed push disabled for live traffic until Mobile and Operations verify
real handsets, Apple credentials and environment, rejection handling, revocation
and the production ingress. The [disposable fixture](test-apprise-push.sh)
uses the pinned Apprise API and Core 2.5.0 and intercepts outbound provider
requests. Its synthetic replies prove the request shape and gateway behavior
only. See the [Notifications guide](../api/src/Modules/Notifications/README.md)
for the queue, migration and tenant controls.

## Prepare the private gateway

- Use an isolated administration host with Python 3.11+, `requests` and
  `cryptography`. Restrict the trusted inventory and secret injection to
  operators. Serialize all administrator writes to a revision. Apprise's
  create and lock calls are separate and have no compare-and-swap operation.
- Give each replica a direct private HTTPS origin. List every replica, including
  standbys. Use a trusted CA in the Python trust store. The utility ignores
  proxies and .netrc and disables redirects. It sends administrator credentials
  to **every listed origin**. Never accept this file from a tenant.
- Set `APPRISE_AUTH_REQUIRED=yes`, `APPRISE_CONFIG_LOCK=yes`,
  `APPRISE_ALLOW_TEMPLATES=yes`, `APPRISE_API_ONLY=yes`,
  `APPRISE_STATELESS_MODE=disabled`, `APPRISE_ATTACH_SIZE=0` and
  `APPRISE_REMINDER_ENABLED=no`. Reserve the management endpoints for
  operators. Limit worker access to the pinned configuration and
  single-token request through a private HTTPS ingress. Block arbitrary
  targets, multiple recipients, overrides and all direct access around it.
  A locked Apprise login alone does not enforce these restrictions.
- Allow only the required provider destinations. Remove payloads, provider
  diagnostics, request bodies and credentials from logs and traces. Protect
  Apprise storage, backups and mounts as secrets.

## Plan one revision

Use one manifest per tenant, platform, profile and revision. Profile and
revision accept 1–100 ASCII letters, digits, underscores, dashes or dots,
without a leading dot. Replace these examples with operator-controlled values.

`firebase.json` selects one project.

```json
{
  "TenantId": "11111111-1111-4111-8111-111111111111",
  "Profile": "mobile",
  "Revision": "v1",
  "Platform": "Fcm",
  "ProjectId": "wallow-lab",
  "Replicas": ["https://push-a.example.org", "https://push-b.example.org"]
}
```

`apple.json` selects a bundle and a dedicated Gorush service.

```json
{
  "TenantId": "11111111-1111-4111-8111-111111111111",
  "Profile": "mobile",
  "Revision": "v1",
  "Platform": "Apns",
  "BundleId": "com.wallow.mobile",
  "Environment": "sandbox",
  "GorushDomain": "example.org",
  "Replicas": ["https://push-a.example.org", "https://push-b.example.org"]
}
```

Run from the repository root. The read-only plan uses no credentials or network.

```sh
python3 scripts/provision_apprise_push.py plan firebase.json
python3 scripts/provision_apprise_push.py plan apple.json
```

The output includes the platform tag and the matching `ConfigurationKey` and
`Username` expected by [the adapter](../api/src/Modules/Notifications/Wallow.Notifications/Delivery/ApprisePushAdapter.cs).
For a change to any provider setting, secret, destination or trust boundary,
issue a fresh revision and new credentials. Never repurpose a revision.

## Provision and check

Inject `APPRISE_USER` and `APPRISE_PASSWORD` for gateway administration.
Generate a distinct `APPRISE_PUSH_PASSWORD` per revision. Use 32–255 ASCII
letters, digits, dashes or underscores for sender and Gorush passwords.
Keep secrets out of manifests, shell history and source control.

- **Firebase** requires the same immutable service-account JSON at
  `/run/secrets/<ConfigurationKey>.json` on the administration host and
  each replica. Use a dedicated key-only mount, permit just that directory
  via `APPRISE_ALLOW_PATHS` and verify the mounted secret version on each
  replica independently. The utility checks the local project ID, RSA
  signing key, 5,000-byte limit and Google token endpoint. Grant the account
  send permission for that project only. Permit egress to
  `oauth2.googleapis.com` and `fcm.googleapis.com`.
- **Apple** requires separate Gorush installations at
  `https://gorush-sandbox.<GorushDomain>/api/push` and
  `https://gorush-production.<GorushDomain>/api/push` for the environments
  in use. Inject `APPRISE_GORUSH_USER` (same syntax as the profile name)
  and a dedicated `APPRISE_GORUSH_PASSWORD`. Configure verified TLS, Basic
  authentication, the corresponding Apple key, environment and bundle,
  synchronous feedback and no automatic resend. Verify those settings at
  Gorush. The saved URL pins the hostname, iOS platform and bundle. It cannot
  verify how Gorush connects to Apple.

For each manifest, load the corresponding secrets before running these commands.

```sh
python3 scripts/provision_apprise_push.py provision firebase.json
python3 scripts/provision_apprise_push.py check firebase.json
```

Provision creates a missing configuration and locks its sender login. Repeating
it checks the existing revision without overwriting it. The read-only check
verifies the saved YAML, one enabled non-optional route and tag, a required
`token` template, zero retries, sender authentication and denied configuration
reads. Neither operation sends a notification or proves remote
key contents. On failure, keep the revision disabled. Replica positions in
errors are one-based. A partial write may remain. Reconcile or revoke on
**all** replicas before proceeding.

## Activate, rotate and revoke

1. Copy the non-secret plan fields into one entry in
   `Notifications:ManagedPush:Routes` on every Wallow worker. Add the
   approved private HTTPS ingress `Origin` without a trailing slash, inject
   `Password` from the sender secret and set `Enabled` for the verified route.
   Keep `RejectsBeforeSendOn429` false unless the ingress proves rejection
   before submission. Keep enqueue and dispatch paused until release gates pass.
2. In the tenant's push administration, select the exact profile and
   revision. The example Firebase request to `PUT /v1/admin/push/config`
   uses `{"platform":0,"credentials":"apprise:mobile:v1"}`. Use platform
   `1` for Apple. New tenant configurations start enabled. Replacements
   preserve the tenant's enabled state. Check the selected tenant and platform
   before changing it. Repeat the gateway check after changes and periodically
   to detect drift. Wallow does not query the management API at send time.
3. To retire a route, disable the tenant platform or select its verified new
   revision. Remove the previous revision from all workers, block the old
   sender at ingress and wait for in-flight attempts to settle. Treat ambiguous
   responses as unknown. An Apprise 424 cannot authorize deactivation or retry.
4. With the old manifest and administrator credentials, revoke from all
   listed replicas. This works without old provider or sender secrets.
   Tenant deletion alone cannot perform this step.

   ```sh
   python3 scripts/provision_apprise_push.py revoke firebase.json
   ```

5. Revoke checks that both configuration and per-route login are absent.
   Repeat after any unreachable replica recovers, before it returns to service.
   Remove retired mounts, credentials and secret versions and revoke the old
   provider key where dedicated. Check backups and restore procedures so a
   revoked revision cannot reappear.

Native profiles carry title and body only. The adapter accepts FCM registrations
with two nonempty ASCII letters/digits/dash/underscore components separated by
one colon, up to 1,024 characters total. APNs requires 64 hexadecimal digits.
Other token shapes require separate verification. The adapter rejects lossy
text and caps the serialized title and body at 3,968 bytes. A gateway
acknowledgement gives no device receipt.

## Verify the installation

Use the [physical device checklist](notifications/acceptance.md#mobile-trials-63-and-64)
for each enrolled project or Apple environment. Keep the route blocked until
the controlled device, negative recipient and rotation trials pass.
