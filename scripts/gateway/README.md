# Private notification gateway

Use a separate [Compose project](../../docker/docker-compose.notification-gateway.yml) for each environment and trust boundary. Use a separate service account per application and approved route. This deployment runs the pinned Apprise API and core 2.5.0 in the same process as the [send handler](gateway.py). There is no raw Apprise listener, management port or published host port. Provisioning runs locally before the TLS listener starts. The [server configuration](gunicorn.conf.py) uses two synchronous workers and TLS 1.2 or later.

## Prepare one project

1. Start from the deployment bundle. Copy [the example](../../docker/.env.notification-gateway.example) to `/etc/wallow-gateway/gateway.env` outside the checkout. Choose a private DNS name for `GATEWAY_HOST` and issue its certificate from a CA the API trusts. Put the leaf certificate first in the full chain. Install the certificate, private key and route manifest as separate files. Grant read access only to the operators and the mapped container UID 65532. Account for user namespace mapping on rootless engines. The mounted Python files must also be readable by this UID.
2. Create the **gateway** manifest as a nonempty JSON array. Replace both placeholders in the following example with distinct random credentials from a secret store. Repeat for each authorized configuration. Use separate values for every gateway sender password and every provider password. Each is 32–255 letters, digits, underscores or dashes. Each key and username is unique. Use a new key for each immutable route revision.
3. Keep `Destinations` set to an explicit list of approved test mailboxes, numbers or tokens until live acceptance passes. For an authorized production audience that changes at send time, `"dynamic"` permits a single validated recipient chosen by the authenticated application. Wallow remains responsible for ownership, consent, purpose and spending limits.

```json
[
  {
    "ConfigurationKey": "inquiries",
    "Username": "inquiries",
    "Password": "<dedicated gateway sender secret>",
    "Tag": "email",
    "Destinations": ["verification@example.org"],
    "From": "inquiries@example.org",
    "SmtpHost": "relay.example.org",
    "ProviderUser": "relay-inquiries",
    "ProviderPassword": "<dedicated SMTP secret>",
    "AllowAttachment": false
  }
]
```

Use a key of 1–100 ASCII letters, digits, underscores and dashes starting with a letter or digit. Usernames may also contain dots, except in the first position, and may start with a dash or underscore. Use the same syntax for SMTP usernames. The [Wallow deployment guide](../../docs/operations/deployment.md#choose-a-notification-mode) describes the separate **application** secret. Copy only its authorized `ConfigurationKey`, `Username`, `Password` and `Tag` from this manifest. Set `Origin` to `https://gateway.example.org:8443` with your own hostname. Leave `RejectsBeforeSendOn429` false. Keep the provider secrets and TLS private key off Wallow.

## Connect only approved peers

Run these commands from the bundle root. Use a trusted shell environment because exported values can override the env file.

```sh
docker compose -p wallow-gateway --env-file /etc/wallow-gateway/gateway.env \
  -f docker/docker-compose.notification-gateway.yml config --quiet
docker compose -p wallow-gateway --env-file /etc/wallow-gateway/gateway.env \
  -f docker/docker-compose.notification-gateway.yml up -d --wait
```

- Set `NOTIFICATIONS_NETWORK=wallow-gateway_sender` for the API in managed or mixed mode. The gateway hostname resolves on that internal network. Restrict membership to the gateway and authorized API containers. Never expose it through the public edge. Block access to host services, Docker sockets and unapproved DNS or network paths at the host firewall.
- Both networks are internal. The gateway has **no Internet route**. Attach only the approved relay to `wallow-gateway_delivery` with a DNS alias matching `SmtpHost`. Require SMTP over verified implicit TLS on port 465. Restrict each authenticated relay account to its enrolled sender. For HTTPS providers an operator must supply a restricted egress path such as a TCP relay with only the listed DNS aliases on the delivery network and one fixed upstream per alias. Preserve end-to-end certificate checks. Verify the actual firewall, relay, DNS, sender, destination and receipt before enabling sends.
- Enforce single submission at relays and load balancers. Keep request logging, body capture, provider diagnostics and tracing off. Protect swap, core dumps, memory, credentials and backups. The container uses a read-only root and temporary filesystems for config, storage and uploads. Recreate it after a crash to clear residual working files. Capacity, request budgets and timeouts need testing with the approved provider.
- Health checks validate the listener after startup has verified the effective settings, one enabled service per route, its required template, zero retries, locked authentication and denied anonymous reads. Health does not establish provider availability. A plain `gateway submission` line counts an attempt before Apprise receives it. Only a verified success returns HTTP 200 with empty details. Provider rejection can surface as HTTP 424 even after acceptance. Treat ambiguous results as unknown and reconcile externally.

## Inspect the running project

From this exact extracted bundle on the local Docker host, set the approved
container IDs and hostname from the deployment inventory. Use Python 3.11+
and a trusted local Docker context. Attach only approved relay peers first.

```sh
python3 scripts/gateway/check_runtime.py --gateway "$GATEWAY_ID" --host "$GATEWAY_HOST" \
  --sender wallow-gateway_sender --delivery wallow-gateway_delivery \
  --relay "$RELAY_ID" --before-api
```

Repeat with `--caller "$API_ID"` in place of `--before-api` after starting
the paused API. Repeat `--caller` and `--relay` for each permitted peer.
For another application add `--additional-sender NETWORK CONTAINER`. Supply
`--firebase-key CONFIGURATION_KEY` per mounted public enrollment identifier
and `--ca-file /run/custom.crt` for an approved custom trust file. Never
pass a service account or credential. The primary networks must be internal
Compose bridges with roles `sender` and `delivery`.

This read-only check inspects the image reference, startup command, selected
settings, hardening, mount layout, local code paths, alias and exact network
membership. It cannot establish code integrity, peer identity, file contents,
certificate validity or actual egress. Authenticate the bundle and repeat
[the independent checks](../notifications/acceptance.md) after changes. Keep
Docker inspection output private. A failed check leaves approval blocked.

## Additional routes

All entries require `ConfigurationKey`, `Username`, `Password`, `Tag` and `Destinations`. Supply exactly the following extra fields for each tag. Keep unverified routes disabled.

| Tag | Operator settings and allowed egress |
| --- | --- |
| `email` | As in the example. Set `AllowAttachment` true only for a dedicated shared email route. One local upload may contain up to 10 MiB in an 11 MiB request. Remote uploads, arbitrary URLs and completion webhooks are denied. |
| `sms` | `From` is the enrolled plus-prefixed 11–14 digit number. `ProviderUser` is the Twilio account SID and `ProviderPassword` its dedicated credential. Permit only `api.twilio.com:443`. The welcome route remains dormant without an approved consent source. |
| `fcm` | Set `Profile` to the [Firebase profile](../provision_apprise_push.md#plan-one-revision) and include this instance’s exact HTTPS origin with port 8443 in `Replicas`. Bind only the matching service-account file read-only at `/run/firebase/<ConfigurationKey>.json` using a site-specific Compose override. Permit only `oauth2.googleapis.com:443` and `fcm.googleapis.com:443`. |
| `apns` | Set `Profile` to the corresponding Apple profile with this instance in `Replicas`. Add `ProviderUser` and `ProviderPassword` for Gorush. Permit only `gorush-<Environment>.<GorushDomain>:443`. Verify the Apple environment and bundle on the Gorush service. |

For native routes use `python3 scripts/provision_apprise_push.py plan <profile-file>` to derive the key and username. This container provisions from the local manifest. The standalone utility’s remote management operations apply to independently administered replicas with an operator endpoint.

## Revoke and verify

Pause the affected sends and fence egress first. Reconcile in-flight attempts, then remove the retired enrollment and key mounts, revoke external credentials and recreate every replica with `up -d --wait --force-recreate`. Stopping the project is appropriate when no approved routes remain. Never restore a revoked manifest. Confirm the old login cannot submit before reopening egress. Keep old routes only while they are still authorized to drain pinned work.

From a source checkout run `./scripts/test-notification-boundary.sh` with Docker Compose, Python 3.11+ and OpenSSL. The disposable project checks TLS, settings, two service accounts, zero upstream submissions on rejected requests, SMTP receipts, temporary files and sanitized diagnostics. Native and SMS requests use synthetic provider replies on the isolated network. Repeat after each image change. Record approved live evidence separately.

## Add a second application

Run `./scripts/test-notification-boundary.sh` from a checkout to reproduce the
[reports fixture](test_boundary.py). Wallow and the Python reports client have
separate internal networks. Only the gateway joins both. Each client mounts
its own sender credentials and the public TLS certificate. The reports client
uses the standard library and the same JSON contract. It has no provider SDK,
SMTP secret or access to Wallow's accounts.

Within one approved trust boundary, enroll a new immutable key, dedicated login,
provider account and sender. Start with a single test recipient and no uploads.
Attach the gateway to the new internal sender network with the same TLS hostname.
Give the second application only that network, the trusted origin and its own login.
For separate trust boundaries deploy a separate gateway project. Independently
check both directions of account isolation and the actual relay envelope.

For example, the fixture sends this body over authenticated HTTPS to
`/notify/second`. Keep authentication in the client's secret store.

```json
{
  "tag": "email",
  "template": { "recipient": "Reports+Fixture@example.org" },
  "title": "Daily report",
  "body": "<p>Ready for review</p>",
  "format": "html"
}
```

A swapped login, another destination or an upload must produce zero submissions.
The client owns its audience policy, idempotency and reconciliation of ambiguous
results. Route credentials, uploads and delivery plugins stay on the gateway.
