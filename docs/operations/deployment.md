# Wallow production deployment

Use the [wallow installer](https://github.com/bc-solutions-coder/wallow/blob/main/wallow)
from the deployment directory. It operates the production Compose project in `docker/`.
For local development see the [developer guide](../getting-started/developer-guide.md).

## 1. Install from prebuilt images

Use a dedicated Linux amd64 or arm64 Docker host with Compose v2.30+, Bash 4+,
OpenSSL, tar, sha256sum, sed and grep. Reserve space for two sets of images
and full volume snapshots. Verify the Docker context and host before proceeding.
Use encrypted storage for the installation directory, Docker volumes and
`docker/.wallow/backups`. Keep operator directories private (mode `0700`).
The launcher compresses snapshots without encrypting them. Together the Valkey
key ring and PostgreSQL data can reveal protected message content.
Keep access restricted to operators until first-admin setup is complete.
For direct HTTPS, configure DNS and allow certificate validation on ports 80 and 443.

From a trusted, successful **full main push** CI run, download
`wallow-deploy-<commit-sha>-<attempt>`. Unzip it in a new directory and unpack
`wallow-deploy.tar.gz`. See [CI and publication](ci-publication.md) for which
runs produce images and how registry publication works.

Choose one image source.

- **CI archives.** Download `images-app-<run-id>-<attempt>` and
  `images-infra-<run-id>-<attempt>` from that same run and attempt. Unzip into
  `app/` and `infra/` respectively. Run
  `./wallow import app/images.tar.gz infra/images.tar.gz`. The importer checks
  both hashes against the bundled lock before loading CI image tags and tagging
  the matching platform. Keep both archives and use the printed `sha-…` version.
  Third-party images can still require a registry pull.
- **Registry.** Confirm publication of all images for the chosen version,
  including the auth variant for your routes. Authenticate to GHCR if private.
  Use an exact release such as `1.2.3` or `sha-` followed by the full
  40-character lowercase commit hash. A successful validation alone doesn't
  establish that a tag is published.

For a **new** deployment run `./wallow init app.example.org` with your own host.
This generates private `docker/.env.production` and a domain-specific
`docker/seed.local.json`. It refuses to overwrite existing files. Choose a
[notification mode](#choose-a-notification-mode) and a unique, stable
`COMPOSE_PROJECT_NAME` and configure routing and the [observability mode](#choose-an-observability-mode) below. Compose accepts nonempty
placeholder strings for required fields. The installer checks for remaining
`CHANGE_ME` settings, with `VERSION` supplied on the command line.

Replace `VERSION` with the chosen tag. Review the image list before installing.

```bash
./wallow check VERSION
./wallow install VERSION
./wallow status
```

`check` validates local configuration and engine access. Managed routes require
the exact API image locally. Import the archive or pull
`ghcr.io/bc-solutions-coder/wallow:VERSION` before checking them. DNS, SMTP, remote
image availability, credentials against existing volumes and public routes need
separate verification. `install` requires an unused project, pulls missing
images and waits for Compose health checks. For existing data see
[updates and recovery](#updates-and-recovery).

### Choose a notification mode

For an upgrade copy the `NOTIFICATIONS_*` settings from
`docker/.env.production.example`. The selector is independent of the edge and
observability settings. Start with sends paused during a cutover.

| `NOTIFICATIONS_MODE` | Installation |
|---|---|
| `direct` | The default uses authenticated SMTP with STARTTLS. Supply all seven `SMTP_*` values, including the sender name and `SMTP_USE_SSL=true`. |
| `disabled` | No external notification transport. Mail-dependent features such as password reset cannot deliver. |
| `mixed` | Keep direct SMTP for existing callers and enable selected managed channels. Supply SMTP settings and a route file. |
| `managed` | Enable managed inquiry, Identity and shared mail together. Set `ManagedEmail` flags `EnqueueEnabled`, `IdentityEnabled` and `SharedEnabled` to true. Legacy direct callers fail closed. Verify every required tenant and purpose before cutover. |

Only `mixed` and `managed` use the route file. In other modes clear
`NOTIFICATIONS_CONFIG_FILE`. Remove unused SMTP credentials from the host file.
The API and its isolated configuration check receive only the selected settings.
The application still needs a healthy database, Valkey key ring and its other
normal dependencies. A provider outage does not block startup.

For example, use these settings while preparing managed email.

```dotenv
NOTIFICATIONS_MODE=managed
NOTIFICATIONS_NETWORK=wallow-gateway_sender
NOTIFICATIONS_GATEWAY_ORIGIN=https://gateway.example.org:8443
NOTIFICATIONS_CONFIG_FILE=/etc/wallow/notifications.json
NOTIFICATIONS_SEND_PAUSED=true
NOTIFICATIONS_RECOVERY_REQUIRED=false
```

1. Deploy the gateway separately using `scripts/gateway/README.md` in the
   bundle. Set `NOTIFICATIONS_NETWORK` to its private `<project>_sender`
   network. Only the Wallow API joins this sender network as a client. Keep the provider network and
   management credentials separate. Require a trusted certificate matching
   the private HTTPS hostname. Apply egress controls outside Docker too.
2. Use `scripts/notifications/routes.example.json` and the accompanying
   `README.md` to prepare a **private copy outside the checkout**. The JSON
   root contains the selected `ManagedEmail`, `ManagedSms` and `ManagedPush`
   sections. For each purpose specify the approved tenant or platform scope,
   immutable revision, HTTPS origin, key, single tag and locked sender login.
   Use independent credentials per gateway configuration. Keep provider keys
   and gateway administration secrets out of this file. The example enables
   the managed producers with dispatch off. For inquiry-only `mixed` mode,
   set `IdentityEnabled` and `SharedEnabled` to false, remove `PlatformRoutes`
   and keep only the `inquiries` sender routes. Supply direct SMTP settings.
3. Point `NOTIFICATIONS_CONFIG_FILE` at the host file. A relative path starts
   in `docker/`. Grant read access only to the operator and the mapped API user
   (container UID 1654). Compose mounts the file read-only at
   `/run/secrets/notifications.json`. Rotate the file atomically and recreate
   the API to pick up changes. Back up current permissions and revocations
   separately. Never restore a revoked revision.
4. Run `./wallow check VERSION`. The API image validates the route file with
   networking disabled. With no local image, `direct` and `disabled` checks
   cover local settings only. Install, update and rollback always require a
   successful image check before changing the deployment. Applying managed
   settings also requires the internal gateway network with the Compose
   role `sender`. Run the [gateway inspection](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/gateway/README.md#inspect-the-running-project)
   with the approved host and peers before and after attaching a paused API. Before enabling
   delivery verify the intended sender, recipient, opt-outs, failures and
   latency with controlled test accounts for each provider. Record the release
   evidence separately for each external flow in `scripts/notifications/flows.csv`.
   Use the registered local acceptance tests for inbox and SSE. Direct
   transports use an operator enrollment ID and revision for the hash.
   Use the [support procedure](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/notifications/README.md)
   in the deployment bundle. Use `scripts/notifications/release.py --prepare`
   with the record path, `--environment`, `--flow`, channel, hashed route,
   revision and both builds. Collect the [operator evidence](https://github.com/bc-solutions-coder/wallow/blob/main/scripts/notifications/acceptance.md)
   including `inventory.txt` and repeat the check without `--prepare`.
   Refresh older records before using them.
   Set `DispatchEnabled` and clear the global pause only after approval.

Before changing deployments, fence old hosts and provider egress. Run
`psql -X -f scripts/notifications/inventory.sql` against each migrated database
using a restricted connection. Repeat after startup while paused. A fresh
installation may lack the job schemas. On an upgrade, investigate missing
stores and any remaining email retry schedule. Review unknown outcomes with
the provider. Never resubmit based on the queue count alone.

For a managed installation, remove all seven `SMTP_*` values from the API
environment. The gateway still needs an enrolled relay account. Remove obsolete
`Smtp:MaxRetries` and `PushSettings` overrides. Keep tenant credentials, VAPID
keys and earlier authorized readers until the previous work has been reconciled.
Use another isolated sender network and credentials for a second application.

#### Pause or change routes at the current version

Block outbound delivery at the gateway or firewall first during an incident.
Set `NOTIFICATIONS_SEND_PAUSED=true`, then run `./wallow check` and
`./wallow apply-notifications` on a stable installation. This stops the API,
runs the database guard and recreates only the API. Allow for downtime.
A failed guard leaves the API stopped. Correct the fault and repeat the command.
An in-flight provider request may already have succeeded. Preserve uncertain
attempts and compare them with independent provider evidence before intervening.

For a planned rotation, keep old, still-authorized email routes in
`ManagedEmail.RetiringRoutes` while queued work drains. New operations use the
current revision. Before changing mode or switches check pending operations
for every channel and tenant. Verify the target still has an authorized reader
and route for each one. Never repoint pending attempts to another destination.
Keep sends paused when no safe route remains. After the checks in
`scripts/notifications/README.md`, clear the pause and repeat the apply command.
See `scripts/notifications/privacy.md` for storage and incident procedures.

## 2. Routing Topologies

Set `WALLOW_EDGE` in `docker/.env.production`. All modes publish **loopback**
ports for API, auth and web (defaults `127.0.0.1:8080`, `:8081`, `:8082`).
Only trusted processes should have access to these listeners or the Docker bridge.

| Mode | Ingress | Required configuration |
| --- | --- | --- |
| `direct` | Caddy owns 80 and 443 | `docker/caddy/Caddyfile.production` uses `WEB_PUBLIC_URL`. For subdomains set `CADDYFILE_HOST_PATH` to a custom file. |
| `external` | No edge profile | Configure your own proxy on the host or trusted bridge and enforce HTTPS. |
| `pangolin` | Newt tunnel to a Pangolin site | Use subdomains. Set `PANGOLIN_ENDPOINT`, `NEWT_ID`, `NEWT_SECRET` and the three domain labels below. Newt has Docker socket access. Use only one tunnel for these credentials. |

**One host.** The generated URLs are the web origin without a trailing slash,
that origin plus `/api` and the origin plus `/auth`. Keep `API_PATH_BASE=/api`
and `AUTH_BASE_PATH=/auth`. Forward both full paths. The bundled Caddy routes
`/api` directly to the API. This also captures browser requests intended for
the dashboard's `/api/*` BFF, which attaches credentials. Verify a signed-in
browser operation before rollout. Use separate origins if both routes are needed.

**Subdomains.** Set `API_PATH_BASE=` and `AUTH_BASE_PATH=` explicitly empty.
Use three distinct HTTPS origins in `WEB_PUBLIC_URL`, `API_PUBLIC_URL` and
`AUTH_PUBLIC_URL`. For Pangolin, set `PANGOLIN_RESOURCE_DOMAIN`,
`PANGOLIN_API_DOMAIN` and `PANGOLIN_AUTH_DOMAIN` to their respective hostnames.
Check the cookie domain, seed callbacks and trusted peers against the
[reverse proxy guide](reverse-proxy.md). Changing the prefix selects the other
prebuilt auth image.

### Choose an observability mode

For local development see [Trace your first inquiry](../getting-started/observability.md). For release sign-off record the [telemetry checks](ci-publication.md#telemetry-release-evidence).

Keep the three selector lines together in `docker/.env.production`. Set the mode before the derived file list. Both the CLI and native Compose use the same app images. The ingress profile is independent.

```dotenv
OBSERVABILITY_MODE=disabled
COMPOSE_PATH_SEPARATOR=:
COMPOSE_FILE=docker-compose.production.yml:compose.${OBSERVABILITY_MODE}.yml
```

| Mode | Services and required values |
|---|---|
| `centralized` | Use an existing collector when available. Set `OTEL_EXPORTER_OTLP_ENDPOINT=https://collector.example.org:4318`. Supply authentication and tenant headers per service. No bundled stack starts. |
| `bundled` | Alloy and Grafana LGTM run on the private network. The installer requires a private `GF_ADMIN_PASSWORD`. The generator creates one for you. Sign in as `admin` on `127.0.0.1:3001`, or use the configured `GRAFANA_PORT`. Anonymous dashboard access is disabled. |
| `disabled` | The default. No exporters or bundled services. Console logging continues. |

When upgrading, remove `WALLOW_OBSERVABILITY` and its old profile. Map true to bundled and false to disabled. Copy the new selector lines and telemetry options from the example. Keep the old environment and release files protected for rollback. Run `./wallow check VERSION` from the deployment root. With raw Compose, use the following from `docker/` after setting the release, domain and secrets. Use `pangolin` for a tunnel or omit the profile for external ingress.

```sh
docker compose --env-file .env.production --profile direct config --quiet
docker compose --env-file .env.production --profile direct up -d --no-build
```

Passing only `-f docker-compose.production.yml` bypasses the selector. Do not print rendered configuration into shared logs. Shell variables can override the env file with raw Compose.

For a private central receiver, put separate header maps in `docker/otlp-secrets/` or outside the checkout. Set `API_OTLP_HEADERS_FILE`, `AUTH_OTLP_HEADERS_FILE` and `WEB_OTLP_HEADERS_FILE` to paths relative to `docker/` or absolute host paths. Give just the matching container UID read access. Each map is mounted read-only at `/run/secrets/otlp-headers.json`. An unset path mounts an empty map. Example file content is `{"Authorization":"Bearer <token>","X-Scope-OrgID":"<tenant>"}`. Bind the token to that destination and use a trusted CA. Use a private upstream collector for conversion if a vendor does not ingest OTLP/HTTP protobuf. A central Wallow gateway needs a separate registration, bearer, `X-Wallow-Environment` and `X-Wallow-Release` for each service. For a registered browser relay use the complete registered host configuration without a direct override on that host.

For a logs-only destination set `OTEL_LOGS_EXPORTER=otlp`, `OTEL_TRACES_EXPORTER=none` and `OTEL_METRICS_EXPORTER=none` in centralized mode. Infrastructure container log collection is separate. If enabled externally, select only infrastructure services and redact sensitive fields. Do not also tail application events sent via OTLP.

#### Change the destination at the same release

Validate the next receiver with a synthetic request. Save the old environment, release and Compose files. Edit the mode and run preflight. Start the bundled pair first if selected. Apply only the three app services with healthy dependencies. A restart may interrupt requests.

```sh
# From docker/, only when switching into bundled
docker compose --env-file .env.production up -d --wait --no-deps grafana-lgtm alloy
# All modes
../wallow apply-notifications
docker compose --env-file .env.production up -d --wait --no-deps --no-build wallow-auth wallow-web
```

Query a new synthetic request at the selected destination. Confirm the previous receiver gets no new requests after queues drain. When leaving bundled, stop only the old pair in the same project using the previous override and its password.

```sh
docker compose --env-file .env.production -f docker-compose.production.yml -f compose.bundled.yml stop alloy grafana-lgtm
```

Restore the previous settings and repeat the apply and probe to reverse the change. Avoid orphan removal and volume deletion. History stays at its original destination. Bundled LGTM is for evaluation. Recreation can discard its data and local UI changes. Use the independent storage project for persistent central operation.

## 3. First Boot Sequence

PostgreSQL starts before `wallow-migrations`. Successful migrations unblock
`wallow-seeder` and `wallow-notification-guard`. The API waits for the guard,
the offline `wallow-notification-check`, the seeder, `api-cert-init` and healthy
PostgreSQL, replica, Valkey and Garage services. It generates missing
[OpenIddict certificates](key-rotation.md) in `api_certs`. Auth and web wait
for the API. Expect successful one-shot containers to exit with code zero.
The API container check looks for a listening port. Verify HTTP readiness too.

### The production seed file

The seeder reads `SEED_FILE_HOST_PATH` at `/app/seed.production.json` instead
of its development seed. The installer derives the local file from
[`docker/seed.production.json`](https://github.com/bc-solutions-coder/wallow/blob/main/docker/seed.production.json).
Keep it readable by the non-root seeder and
free of secrets. Check roles, scopes and the first-party `wallow-web-client`.
Its redirect, post-logout and front-channel logout URLs must use the web
origin with `/bff/callback`, `/` and `/bff/frontchannel-logout` respectively.

Compose injects `OIDC_CLIENT_SECRET` for both the BFF and the seeder's
`ClientSecrets__wallow-web-client`. A secret for an absent client or a
confidential client without a secret fails seeding. The reference seed has
**no admin or organization**. After setup, register other clients through
organization management. See [external applications](../integrations/external-app.md)
and [service accounts](../api/service-accounts.md).

### Setup mode — when no admin exists

On an empty installation check `GET /v1/identity/setup/status` at your
configured API URL. While `setupRequired` is true, most API requests return
`503 Setup.Required`. Setup, health and selected protocol and documentation
paths remain reachable. Keep **all** public entry points restricted, including
the auth proxy. Open `/setup` under `AUTH_PUBLIC_URL` to create the first
administrator, organization and owner membership.

Before opening access, verify setup is complete, API `/health/ready` succeeds,
auth and web `/health` respond under their public URLs, discovery advertises
the expected issuer, and dashboard login, an authenticated request and logout
work. If setup reappears after an upgrade, close access and verify the database
and memberships before creating anything.

## 4. Operating the deployment

### Confirm the target and take a backup

1. Confirm the host, Docker endpoint, deployment directory, project name,
   selected edge, active version and `./wallow status`. Compare the expected
   volumes with `docker volume ls --filter "label=com.docker.compose.project=PROJECT"`
   after substituting the exact project name. Stop on unexpected resources,
   shared writers or a pending operation. Confirm adequate space and a
   maintenance window.
2. Drain requests, pause other writers and run `./wallow backup` while the
   stack is running. **Expect downtime.** It stops running project containers,
   archives project-labelled volumes with BusyBox and attempts to restart the
   previously running containers even on backup failure. Verify status and
   readiness again.
3. Locate `docker/.wallow/backups/<UTC>-<pid>/`. Require `COMPLETE`, a readable
   archive for every expected volume and copies of `.env.production`,
   `seed.json`, `docker-compose.production.yml`, `compose.notifications.yml`,
   the observability override and, for direct mode, `Caddyfile`.
   The archived environment has both notification safety flags set to true.
   The archived PostgreSQL data directory contains a fresh `.wallow-restore`
   identifier. Preserve it with the volume. The running database is unchanged.
   Check especially `postgres_data`, `valkey_data`, `garage_meta`, `garage_data`
   and `api_certs`. Preserve replica and Caddy volumes when present.
4. Encrypt and copy the snapshot off-host with restricted access and integrity
   checks. Retain the original trusted deployment bundle, image versions,
   installer state (`current` and `previous` when present), custom mounts and
   external configuration separately. The snapshot includes secrets and
   private keys. It excludes external services, the separate managed route
   file and the installer's version records. Rehearse recovery before depending on it.

### Updates and recovery

- **Update.** Preserve a verified backup and prior images first. Unpack the
  matching bundle separately, compare changes and carry forward the live
  configuration, seed, mounts and `docker/.wallow` state. Keep a single active
  deployment directory. Import matched archives if needed. Run
  `./wallow check VERSION` and review [migration compatibility](../development/database-migrations.md).
  Fence workers outside this project and revoke their database access.
  Then run `./wallow update VERSION`. Keep managed sends paused
  until all readers understand the new schema, old queued work is reconciled
  across tenants and the retired email schedule is absent.
  Adoption of a manual installation requires
  `VERSION` in the environment file pinned to the running API image.
- **Interrupted deployment.** Keep traffic drained. Check `./wallow status`,
  `./wallow logs` privately, the failed service's exit code and
  `docker/.wallow/{current,previous,pending}` where present. Verify the actual
  database schema and migration histories. A fresh update or rollback normally
  takes an offline snapshot after pulling images. A pending retry skips this
  backup. Preserve the last good snapshot and retry the same install or update
  target only after correcting the fault. Keep state files intact.
- **Compatible rollback.** Set `NOTIFICATIONS_SEND_PAUSED=true` and confirm the recorded `previous` image works with
  the **current** schema, data, seed and Compose configuration. Only then run
  `./wallow rollback --schema-compatible`. This selects the previous version.
  It does **not** reverse migrations or restore data, secrets or configuration.
  The launcher rejects an image without notification preflight support.
  Preserve the current approved routes and all uncertain attempts. Recheck
  readiness and the first-boot smoke checks above.
- **Incompatible change.** Keep writes stopped. Prefer a reviewed forward fix
  when possible. A full restore discards changes since the snapshot. Establish
  the recovery point, reconcile downstream effects and obtain approval for
  any loss before cutover.

### Rehearse a full restore

Use a separate isolated Docker host with no access to production, mail
delivery, tunnels or webhook destinations.
For an actual cutover, block egress externally on **both** hosts, drain ingress,
run `./wallow fence` on the former deployment and revoke old database, gateway
and direct provider access **before restoring**. The fence stops the project,
disables automatic restarts of running containers and persists both safety flags.
Independently fence any other replicas and workers. Rehearse this sequence
using two disposable hosts. Verify integrity against the off-host record and
use the matching bundle, images and PostgreSQL major version.

1. Reconstruct the installation files and stable version records. Restore the
   seed and Caddyfile at the paths in the recovered environment. Keep secrets
   private. Verify the project name and use an empty Docker engine so the
   same volume names cannot refer to existing data. Keep
   `NOTIFICATIONS_SEND_PAUSED=true` and `NOTIFICATIONS_RECOVERY_REQUIRED=true`
   in every mode. The API must stay stopped.
2. Provision the expected Compose volumes with their original project labels
   before starting services. Map each trusted archive to exactly one **new,
   empty** volume. For an individual rehearsal copy, set `archive` to its
   full path and `destination` to the verified, pre-created scratch volume.
   Run in Bash with both variables set. The guard rejects a missing or
   nonempty destination.

   ```bash
   test -s "${archive:?}" &&
     tar tzf "$archive" >/dev/null &&
     docker volume inspect "${destination:?}" >/dev/null &&
     docker run --rm -i --network none --read-only \
       --mount "type=volume,src=$destination,dst=/data" busybox:1.38.0 \
       sh -ec 'test -z "$(ls -A /data)" && tar xzf - -C /data' < "$archive"
   ```

3. Check ownership and permissions. Recover PostgreSQL, Valkey, both Garage
   volumes and certificates from one snapshot. Start infrastructure in
   isolation, check migration histories and representative records, verify
   Garage object reads, replication and access to the expected keys. Review
   pending jobs and outbox deliveries before starting workers. Follow
   `scripts/notifications/README.md` to quarantine the recovery interval with
   `quarantine.sql` and reconcile attempts against independent evidence.
   The SQL guard refuses a recovered marker without a matching acknowledgement,
   even if someone clears the environment flags. Earlier snapshots without this
   marker still require manual reconciliation. Reapply all revocations, including
   access, destination and device changes. Use current credentials and route
   approvals. Keep ambiguous results on hold.
4. Once reconciled, clear only `NOTIFICATIONS_RECOVERY_REQUIRED`. Keep sends
   paused and run the normal Compose startup with its dependencies and guards.
   Validate the matching application privately with outbound effects blocked.
   Verify readiness, admin access, a tenant-scoped read, a file download and
   login/refresh/logout. Record the result and recovery time. Keep production
   cutover separate from the rehearsal. Ensure only one installation can
   write or deliver messages when routing resumes.
