# Wallow Troubleshooting Guide

Start with the environment, UTC time, failing operation, HTTP status and
[correlation references](request-correlation.md). Inspect logs privately.
Remove secrets, URLs containing signatures, cookies, user data and request
bodies before sharing diagnostics.

## 1. Infrastructure Issues

Identify the Docker endpoint, project name and deployment directory first.
Use the matching controls for each environment.

| Environment | Inspect first |
| --- | --- |
| Aspire | AppHost dashboard and the first failed resource. Check worker exit codes. |
| Manual development Compose | `docker/.env` and `docker/docker-compose.yml`. Use the local commands below. |
| Production | From the verified deployment root use `./wallow status` and `./wallow logs`. Check `docker/.env.production` privately. |
| E2E | The disposable runner and its artifacts. See [E2E testing](../development/testing-e2e.md). |

Keep existing volumes and data intact. Avoid host-wide cleanup and cache
resets. Pause changes if the target is uncertain. For a shared installation
take a [verified backup](deployment.md#confirm-the-target-and-take-a-backup)
before any repair. For a fresh development test use an isolated project,
empty storage, separate credentials and unused ports.

### Manual Compose checks

Run from the repository root with the same environment and project used to
start the development stack.

```bash
docker compose --env-file docker/.env -f docker/docker-compose.yml ps -a
docker compose --env-file docker/.env -f docker/docker-compose.yml logs --tail 60 postgres valkey garage
docker compose --env-file docker/.env -f docker/docker-compose.yml exec postgres \
  sh -c 'pg_isready -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
docker compose --env-file docker/.env -f docker/docker-compose.yml exec valkey valkey-cli ping
```

- **Port in use.** Compare the [local services](../getting-started/developer-guide.md#local-services)
  with active listeners. If you own the conflicting stack, follow
  [stop or switch](../getting-started/developer-guide.md#stop-or-switch).
- **Configuration fails.** Check required values, including the Grafana
  password, against [manual setup](../getting-started/developer-guide.md#manual-compose).
  Use `config -q` to avoid printing interpolated secrets.
- **PostgreSQL.** `pg_isready` checks server availability. Verify the
  application credentials separately against the correct database.
  Editing `POSTGRES_PASSWORD` cannot change an initialized database role.
- **Valkey.** Expect `PONG`. Development Compose injects `REDISCLI_AUTH`
  into the service. Production does not. Use its container health status
  and API `/health/ready` before checking credentials privately.
  Match API `ConnectionStrings__Redis` and web `REDIS_URL` to the intended
  instance. A [Valkey outage](../architecture/caching.md) can affect sign-in,
  session access and real-time delivery.
- **Garage.** An existing name with a different key ID causes startup to
  stop. Recover the original credentials and matching data and metadata
  volumes. Check [file storage](../architecture/file-storage.md#troubleshooting)
  for permissions and signed URL failures.

### API returns 503

For `Setup.Required` check `/v1/identity/setup/status` at the configured
API URL. A fresh production database expects [first-run setup](deployment.md#setup-mode--first-installation).
On an established installation, restrict access and verify the target
database, migrations and installation record before provisioning anyone. For other
503s inspect dependency readiness, proxy responses and worker exit codes.

## 2. Authentication Issues

- **Redirect loop or invalid issuer.** Compare discovery under
  `AUTH_PUBLIC_URL` with the configured issuer, callback and logout URLs.
  Confirm ingress path handling, HTTPS scheme, trusted proxy chain and cookie
  scope in [reverse proxy deployment](reverse-proxy.md).
- **401 or token failure.** Check clock synchronization, expiry, audience
  and the issuer's signing key IDs. Confirm every API replica sees the same
  certificate volume. Consult [key rotation](key-rotation.md) before replacing
  any material. Inspect token metadata only in a trusted environment.
- **Login succeeds but dashboard requests fail.** Check whether `/api` is
  going directly to the API or via web's BFF. Verify the session store,
  cookie settings and CSRF checks. See the [BFF pattern](../integrations/bff-pattern.md).
- **API key rejected.** Check [Identity's PostgreSQL store](../development/database-development.md#api-key-storage),
  the applied migration and the key's expiry and revocation status. The
  [fresh table](../development/database-migrations.md#contexts-and-history)
  does not import prior keys. Keep key material and hashes out of diagnostics.
- **403 or missing tenant data.** Check active organization, membership,
  grants, requested scopes and permissions. See [authorization](../architecture/authorization.md).
  Preserve tenant filtering while investigating.

## 3. Database Issues

For missing tables, migration conflicts and failed upgrades, compare the
deployed schema and migration IDs using [database migrations](../development/database-migrations.md#investigate-a-failed-migration).
For failed updates, review [pending state and rollback compatibility](deployment.md#updates-and-recovery)
before any retry.

For connection exhaustion, inspect counts on the verified database with
a read-only account. Check blocked or long-running transactions, connection
lifetimes and pool limits across replicas before changing limits.

```sql
SELECT state, wait_event_type, count(*)
FROM pg_stat_activity
WHERE datname = current_database()
GROUP BY state, wait_event_type;
```

For a missing write inspect tracking, tenant selection, the transaction
boundary and `SaveChangesAsync`. Read routing depends on the context actually
used. See [database development](../development/database-development.md).

## 4. Messaging Issues

Check whether the request committed, the publishing module and consuming
handler are enabled, and the handler was discovered. Inspect [messaging](../architecture/messaging.md)
and the full `/health` report. Readiness can still succeed with a degraded
`wolverine-dlq` check. Review [dead-letter signals](observability.md#dead-letter-queue-observability),
the first exception and downstream effects. Preserve queued work. Confirm
idempotency and approval before replay, especially for emails and webhooks.

## 5. Test Failures

- **Testcontainers.** Verify `docker info` against the intended disposable
  engine, image access, resource capacity and the test runner's socket
  access. Inspect the failed container privately. Keep cleanup scoped to
  fixtures created by your run.
- **Intermittent failures.** Rerun the smallest affected suite and look for
  shared database state, fixed ports, stale sessions and timing assumptions.
  Confirm the fix under normal parallelism. Use the [testing guide](../development/testing.md)
  for suite selection and isolation.
- **Real-time tests.** Wait for connection and subscription completion
  before publishing. Check tenant, group, authorization, transport and
  cancellation. See [realtime](../architecture/realtime.md).

## 6. Build Issues

Compare installed SDKs and package manager versions with the repository's
[prerequisites](../getting-started/developer-guide.md#prerequisites).
Restore .NET tools and solution dependencies from the root, then check
the first failing project. For JS, use the workspace lockfile and check
package exports, dependencies and build order. See [CI and publication](ci-publication.md)
for the checks selected by a change.

## 7. Frontend Issues

- Run both `pnpm lint` and `pnpm lint:tests` for source and test coverage.
  Use `pnpm check` for the full local set.
- If a changed package appears stale, try `pnpm build --force` once and
  inspect Turbo inputs and dependency declarations.
- Install the browser with `pnpm exec playwright install chromium` for
  browser-mode specs. Check the [frontend test projects](../development/testing.md#frontend-tests)
  if a DOM test runs in Node.
- Use `./scripts/e2e.sh` for backend-dependent browser suites on an isolated
  test host. A standalone browser runner expects its backend to exist.
