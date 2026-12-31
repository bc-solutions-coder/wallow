# Independent observability deployment

This Compose project has a separate lifecycle, network, storage and credentials
from the [application's bundled LGTM stack](../../docs/operations/observability.md).
Run the examples from `docker/` with Bash, Python 3 and Docker Compose v2.
Confirm the Docker host, project and mount before making changes. No service
publishes a host port in the supplied files.

| Scope | Selection | Services |
| --- | --- | --- |
| Storage alone | Base Compose with no profiles | Garage. `setup.py` uses this during provisioning. |
| Storage and queries | `--profile query` | Adds Loki, Tempo, Prometheus and Grafana. `setup.py` ends here. |
| Authenticated ingestion | Both `query` and `ingestion` profiles | Adds the gateway and Alloy. |
| Operator access | Both profiles plus `compose.operator.yml` | Adds an independent Newt and the Grafana identity boundary. Requires verified site configuration. |

Keep the project name, environment files, Compose files and enabled profiles
consistent on later commands. On the base project Grafana disables anonymous
access and self-signup. The operator overlay provisions authenticated viewers.

## Prepare storage and queries

Provision and mount the telemetry disk on the Debian VM first. Choose a parent directory
(default `/srv/observability`) and create its service directories **after mounting the disk**:

```bash
sudo mkdir -p /srv/observability/{garage,loki,tempo,prometheus,grafana}
sudo chown 10001:10001 /srv/observability/{loki,tempo}
sudo chown 65534:65534 /srv/observability/prometheus
sudo chown 472:472 /srv/observability/grafana
```

From the repository's `docker` directory:

```bash
python3 observability/setup.py
```

To use another path, set `OBSERVABILITY_DATA_DIR=/your/mount/path` in
`observability/.env`, or pass it through the environment on the first run:

```bash
OBSERVABILITY_DATA_DIR=/your/mount/path python3 observability/setup.py
```

Persist the path in `observability/.env` for later setup and Compose commands. The shell
value overrides the file for that invocation. On first run setup creates `.env` with the
default path and a generated secret if it does not exist. An existing `.env` must retain
its valid `GARAGE_RPC_SECRET`; do not replace it with the empty example value.

Compose requires each service directory on the Docker host. Garage runs as
root, Loki and Tempo use UID 10001, Prometheus 65534 and Grafana 472. Ensure
the expected disk is mounted before Docker starts, including after a reboot.
An existing directory alone cannot prove this.

Setup starts the pinned upstream Garage image, initializes a single-node
layout, and creates `observability-loki` and `observability-tempo`. Each
bucket has its own read/write key. Rerunning setup preserves keys, objects
and the layout, and reapplies bucket permissions. The final step starts the
query services.

The command generates `observability/.env` and `observability/credentials.local` with
owner-only permissions. Both are ignored by Git. Credentials are written to the file,
never printed. Keep the RPC secret alongside the stored data when moving this deployment.
Do not use Wallow's Garage credentials here.

Loki and Tempo join this project's `storage` network and use
`http://garage:3900`, region `us-east-1`, and path-style S3 addressing. Setup writes separate `loki.local` and `tempo.local` environment files so each service
receives only its own credentials. `grafana.local` holds the generated recovery password;
setup preserves that password on subsequent runs. S3 and RPC have no published host
ports, and no web or admin HTTP service is enabled.

```bash
docker compose --env-file observability/.env -f observability/compose.yml --profile query ps
```

The default project name is `wallow-observability`. For a distinct test deployment, pass
`--project NAME` to setup and `--project-name NAME` to Compose. Run setup from a separate
checkout for each deployment so its local secrets remain independent.

### Persistence and recovery

The data directories are bind mounts and survive container recreation. The
application installer's backup excludes this independent project. Before
moving or restoring anything, stop senders and the verified project using
all active profiles and overlays. Preserve the **entire** mounted data set
together with the deployment files, `.env`, service `*.local` files and any
operator configuration. Protect backups as secrets and verify restoration
on an isolated host. Moving Garage objects alone loses metadata. Losing the
gateway database can lose registration state, rotation deadlines and
revocations. Reconcile that state before accepting new traffic.

Changing `OBSERVABILITY_DATA_DIR` alone can initialize an empty store.
Preserve ownership, verify the mount and permissions, and update the path
in `.env` only after copying the stopped data. Check storage, query and
ingestion health in that order before resuming senders.

Garage is limited to 512 MiB RAM. The initial layout advertises 32 GB capacity; this is a
placement weight, **not a disk quota**. Provision the agreed 60 GB telemetry disk or
filesystem quota manually; setting the path does not allocate space or enforce a quota.

This is a single-node store with replication factor one and no automatic backups. It preserves data
across container recreation, but does not protect against VM or disk loss. Loki retains logs for 336 hours and Tempo traces for 168 hours. Prometheus retains
metrics for 30 days with an 8 GB retained-block limit. This excludes its WAL and head chunks.
Memory ceilings are Garage 512, Loki 1280, Tempo 1024, Prometheus 1024 and Grafana 512 MiB.
Each container rotates operational logs at 10 MB with three files.

Run `python3 observability/storage-readiness.py --data-dir /srv/observability`
with the actual path to collect read-only mount and quota evidence. Exit 2
means unverified. Compare hard limits, available capacity, mount identity
and quota mappings on the deployment host. The script cannot certify them.

Generated configuration contains secrets. Use `config -q` for validation
and avoid printing resolved Compose configuration or container environments.

## Disposable storage verification

Use a separate checkout and an empty data directory. Never remove WAL or cache directories
in an established deployment for this exercise. Prepare service ownership as above and run
setup with `--project observability-proof`. Use a Python container on the private network;
no service port needs publishing. The Python image is a verification tool, not a service.

```bash
# Run from docker/. Export the prepared disposable path for every command.
: "${OBSERVABILITY_DATA_DIR:?Set a new disposable path first}"
export OBSERVABILITY_DATA_DIR
python3 observability/setup.py --project observability-proof
# Wait for Loki /ready, Tempo /ready and Prometheus /-/ready before seeding.
evidence=$(docker run --rm -i --network observability-proof_storage \
  python:3.13-alpine python - seed < observability/verify.py)
docker compose --project-name observability-proof --env-file observability/.env \
  -f observability/compose.yml --profile query up -d --force-recreate
docker run --rm -i --network observability-proof_storage python:3.13-alpine \
  python - query --evidence "$evidence" < observability/verify.py
```

`seed` writes a unique log and trace, records an existing self-scraped metric timestamp,
and requests Loki/Tempo flush. `query` retries for two minutes, checks the exact log and
trace marker, forces Tempo block-only lookup, and queries the historical metric timestamp.
Retain the seed JSON as sanitized evidence. A successful recreation query alone does not
prove Loki read Garage: its local WAL could still serve the record. After waiting for
Loki index upload, stop Loki in the **disposable project**, move that project's Loki data
directory aside, create a fresh directory with the same ownership, recreate Loki and repeat
`query`. Success with no local Loki state proves the configured object store supplied the log.

To test project isolation, start and tear down a separate disposable Wallow Compose project,
then repeat `query` against this project. Do not tear down another developer's running stack.
Record the exact Wallow Compose command and project name with the query output.

This proves local persistence and query behavior. It does not prove Debian mount readiness,
quotas, retention under sustained workload, deployed Pangolin trust, or application integration.

## Gateway and collector

For ingestion prepare two additional directories on the same mounted disk.
The example uses the default project and data path. For the disposable tests
use `--project observability-proof` on setup and `--project-name observability-proof`
on Compose with the separate data directory from the previous section.

```bash
sudo mkdir -p /srv/observability/{gateway,alloy}
sudo chown 1654:1654 /srv/observability/gateway
python3 observability/setup.py
docker compose --env-file observability/.env -f observability/compose.yml \
  --profile query --profile ingestion up -d --build
```

Alloy runs as root and the gateway as the .NET image's UID 1654. Setup generates
`gateway.local` with the management credential and `collector.local` with a separate
internal collector credential. Reruns retain both. Only gateway and Alloy receive the
collector credential. Neither management nor collector credentials belong in application
configuration. Setup still starts the storage/query profile by default; the ingestion
profile adds the gateway and Alloy. Include both profiles when stopping the entire project.

The gateway has three private listeners. None is published on the host.

- `gateway:8083/metrics` exposes operator metrics and the enabled service catalog to Prometheus.
- `gateway:8081` accepts authenticated `PUT /control/v1/registrations/{registrationId}`.
- `gateway:8080` accepts authenticated `POST /faro`, `/v1/logs`, `/v1/traces` and `/v1/metrics`.

The control API takes a complete desired registration with `revision`, `clientId`,
`applicationId`, `browserService`, `serverService`, `environments`, `state`, `credentials`
and optional `rotation`. States are `Enabled`, `Disabled` or `Deleted`. Credential entries
contain only `id` and a 64-character hexadecimal SHA-256 `verifier`. Credential IDs may
contain ASCII letters, digits, hyphens and underscores, but no dots. Rotation identifies
`operationId`, `previousCredentialId` and `newCredentialId`, with both credential verifiers
included in the complete update. Application grouping is authorized by the management caller.

The response contains the committed revision, acknowledgement time and rotation deadline.
Identical retries return the original response. Conflicting/stale updates return 409,
and deletion permanently prevents resurrection. Rotation retires the previous credential
24 hours after its first acknowledgement; retrying an operation cannot extend that deadline.
Omitting a credential revokes it permanently. Disablement also revokes current credentials;
re-enabling requires a new credential ID and secret. Suspension should not send disablement.

Application servers authenticate with `Authorization: Bearer credentialId.secret`, set
`X-Wallow-Environment` to an authorized environment and optionally `X-Wallow-Release` to a
bounded release identifier. The gateway replaces identity headers and Faro app metadata.
It never forwards application credentials to Alloy. OTLP supports JSON and protobuf;
Faro supports JSON. Compression is rejected. Limits are 1 MiB per ingestion body,
64 KiB per control body, 16 concurrent forwards, 10 batches/second per registration with
burst 20, and 50 batches/second globally with burst 100. A body-read/export budget is five
seconds. The gateway checks size again after rewriting Faro metadata.
Overload returns 429. A timeout waiting for the collector returns 503.

The gateway reads OTLP acknowledgements up to 64 KiB with generated upstream
protobuf definitions. It preserves the signal's rejected-item count and indicates
warnings with generic text so backend diagnostics stay private. An empty protobuf
response is valid. A malformed success or unexpected redirect returns 500. Treat
delivery as unknown and do not repeat that batch. A transient 429, 502, 503 or
504 can carry a Retry-After delay of up to one day. Abandon the retry if its delay
exceeds the remaining export deadline. An accepted request can still be waiting
in an Alloy queue, so confirm storage by reading back the signal.

SQLite registration state, credential verifiers, rotation deadlines and deletion records
live beneath the gateway data directory. Established ingestion uses only that local registry
and the independent collector/storage services. See [Wallow registration](#connect-wallow-registration) for control-path wiring.

### Gateway verification

Run these from `docker/` after enabling ingestion and query in the isolated
`observability-proof` project. The seed fixture provisions two
registrations through HTTP, forges identity in headers/resources/Faro metadata, and sends
JSON and protobuf logs, traces and metrics plus Faro logs. It prints only query identifiers.
Plaintext application credentials remain inside the fixture process.

```bash
evidence=$(docker run --rm -i --env-file observability/gateway.local \
  --network observability-proof_storage python:3.13-alpine python - \
  < observability/verify-gateway-seed.py)
docker run --rm -i --network observability-proof_storage python:3.13-alpine \
  python - "$evidence" < observability/verify-gateway-query.py
docker run --rm -i --env-file observability/collector.local \
  --network observability-proof_storage python:3.13-alpine python - \
  < observability/verify-collector-boundaries.py
```

The collector-boundary fixture checks 401 responses without the internal credential and
an increased dropped-record counter for an authenticated request missing trusted metadata.
The internal collector credential authenticates gateway-to-Alloy traffic in addition to
network isolation. Application credentials cannot access Alloy directly.

For restart/outage proof, mount `verify-gateway-seed.py` into the Python container and run
it with `--wait-for-restart`, keeping standard input open. After it prints its evidence,
recreate the gateway, or tear down the separate disposable Wallow project, then type
`continue`. The still-running producer sends new logs using its existing credentials.
Pass the first evidence line to `verify-gateway-query.py` with `--after-restart` to assert
those new logs are queryable. These are verification fixtures, not application setup tools.

Backend behavior checks:

```bash
# From the repository root:
./scripts/run-tests.sh api/tests/Wallow.TelemetryGateway.Tests
```

They exercise HTTP listeners and real SQLite files, including retry after restart,
conflicts, persisted deletion, revocation, rotation deadlines across restart, unsupported
protocols, oversized bodies, credential separation, typed OTLP acknowledgements,
partial acceptance, redirects, retry hints and one registration exhausting its
rate allowance while another remains admitted.

## Optional private freshness checks

Run these commands from `docker/` after setup and ingestion are ready. When using
another project name, pass `--project NAME` to setup and `--project-name NAME`
to both Compose commands. Reserve the application `wallow-operations` and service
`wallow-freshness` for this synthetic traffic.

```sh
python3 observability/setup.py --provision-freshness
docker compose --env-file observability/.env -f observability/compose.yml \
  run --rm --no-deps -T freshness --once
docker compose --env-file observability/.env -f observability/compose.yml \
  --profile query --profile ingestion --profile freshness up -d
```

Setup preserves a random registration and ingestion credential in
`freshness.local` (mode 600). Provisioning uses `gateway.local` for a single
management request on the storage network and can be repeated. The running
probe has only its own ingestion credential. Protect both files, keep them out of
images and do not share a checkout between environments. The profile runs the
probe as UID 65534, so the mounted Python script must be readable by that UID.

Once a minute the probe sends one log, span and gauge through the gateway.
It checks Loki by trace ID, Tempo by trace ID and Prometheus by the latest
gauge value for up to 40 seconds. The trace ID never becomes a metric label.
The one-shot command prints seconds per signal, or a failure stage and a
nonzero exit. The daemon exposes age, consecutive misses and time to query
on private `freshness:9091/metrics`. Prometheus discovers it through Compose DNS.
Allow a discovery cycle after startup. Include all three profiles when bringing
the project down. To stop only the probe, use `docker compose --env-file
observability/.env -f observability/compose.yml --profile freshness stop freshness`.

## Read the dashboards

Start at deployment overview to compare HTTP traffic, 5xx fraction and duration
by application, service and environment. The service catalog comes directly from
the gateway registry, so a quiet or browser-only application can still be selected.
Use the investigation dashboard for an individual service and Stack health for
delivery. No data means unknown. The synthetic series describes only the shared
pipeline. A healthy probe cannot confirm an application's SDK is exporting.

The following are operator checks. Alert rules and notifications are disabled
until a deployment has measured its usual traffic and selected recipients.

| Observation | First action |
| --- | --- |
| Missing scrape or missing expected probe | Check Compose profiles, service health and Prometheus targets before drawing conclusions from blank panels. |
| Three consecutive missed checks | Run the one-shot command. For write failures check gateway and credentials. For read failures inspect the affected store's readiness and Alloy failures. |
| Probe healthy, one service silent | Verify environment and service selection, application activity and that process's own queue and loss counters. |
| Rising 401, 413 or 429 | Check registration and environment for 401, reduce batch size for 413 and stagger exports for 429. Do not replay a partially accepted batch. |
| Gateway collector status zero or invalid acknowledgement | Check network reachability, collector health, media type and request budget. The gateway received no complete acknowledgement. |
| Export queue above 80% for five minutes or sustained drops for five minutes | Check downstream availability and disk first. Reduce traffic before increasing the memory budget. Compare dropped items per signal with receiver refusals. |
| Faro writer retries or drops | Check Loki readiness and limits. Native Faro logs use a separate writer from the OTLP queues. |
| Pending revocations or rising oldest revision age | Restore the Wallow outbox worker's private control connection and confirm acknowledgement. If Wallow is down the backlog is unknown. |
| Filesystem usage reaches 80% or 90% | At 80% check mount, quotas, WAL growth and retention. The [Loki 3.7.7 WAL](https://github.com/grafana/loki/blob/v3.7.7/pkg/ingester/wal.go) throttles writes at 90% by default. An ingester can refuse writes while its readiness endpoint still passes. Restore headroom, then confirm a new log through the probe. Never delete active WAL files. |

The gateway reports declared Content-Length separately from the bytes actually
forwarded. A downstream status of zero means no HTTP response headers arrived.
Alloy checks memory before transforming trusted metadata. Its soft and hard
limits are 700 and 850 MiB. Each OTLP signal uses a 64 MiB queue, two workers,
a five-second send timeout and a 30-second retry budget. Keep a distinct
`service.instance.id` for every process lifetime. Prometheus translates it to
`instance`. The verification fixture checks separate replica and restart series.
Loki keeps this attribute out of its index. Use the trusted namespace when
filtering applications and keep credentials and personal data out of payloads.

## Connect Wallow registration

Configure these variables on the Wallow API process through your deployment
configuration. Production Compose does not forward them automatically.

- `Telemetry__ControlEndpoint`: the private gateway control listener URL (port 8081).
- `Telemetry__ManagementSecret`: the management secret generated by `setup.py`, from the
  private `gateway.local` file. This is distinct from application ingestion credentials.
- `Telemetry__IngestionEndpoint`: the public HTTPS gateway base URL returned to registrants.

The API must reach the control listener through a private route. The
independent storage network is internal and separate from the app's bridge.
Provide a restricted management connection before enabling registration. Do not expose
that listener as the public ingestion endpoint. Wallow writes desired state and durable
outbox work in its existing database transaction, then provisions asynchronously. A
configured but unreachable gateway leaves new registrations Pending and retries them.
Missing deployment configuration shows Action required. Once acknowledged, registration
is Active and existing ingestion no longer depends on the Wallow process being available.

Registrants can opt in during client creation or enable observability from the existing
client ledger. Copy the separate server credential when revealed; read endpoints do not
return it again. The browser must never receive this credential.

Routine credential rotation is available after acknowledgement. The old credential
continues working for 24 hours from gateway activation; the ledger shows that deadline.
Another routine rotation is refused while that overlap is active. Revoke the credential
or disable observability to end all ingestion access instead. Both operations show
Pending revocation during a control-path outage and Disabled only after acknowledgement.
Re-enabling after acknowledgement returns a fresh one-time credential.

Deleting a client or its organization stores a versioned tombstone and delivers it through
the same durable path. The independent gateway refuses later resurrection of that
registration. Suspension leaves telemetry access intact. None of these operations deletes
historical logs, traces or metrics before their configured retention expires.

## Operator access through Pangolin

Use a dedicated observability site and credentials. Do not reuse the
application tunnel. From `docker/observability/` prepare private, untracked
copies without overwriting existing configuration.

| Source | Destination | Values to verify |
| --- | --- | --- |
| [.env.operator.example](.env.operator.example) | `.env.operator` | Non-overlapping edge and Grafana subnets, addresses of each peer, public Grafana HTTPS URL and verified identity header. |
| [newt.local.example](newt.local.example) | `newt.local` | Pangolin endpoint and dedicated Newt site ID and secret. |
| [operators.local.json.example](operators.local.json.example) | `operators.local.json` | Replace the sample key with each verified Pangolin identity and map to a distinct Grafana Viewer username. Never map to the recovery administrator. |

Limit secret files to the operator. The allowlist must be readable by the
boundary container. Configure Pangolin to discard client-supplied identity
headers and supply the authenticated value. The sample `Remote-User` name
and peer IPs require deployment verification. Ensure only authorized operators
can access the Grafana resource. Use separate routes.

- Grafana access goes to `operator:8082`. The boundary checks the socket peer
  and allowlist, then sets `X-WEBAUTH-USER`. Grafana trusts the boundary's
  dedicated address and provisions Viewers.
- Machine ingestion goes to `gateway:8080` with application authentication.
  Keep control `8081`, metrics `8083`, Grafana itself and storage off public routes.

From `docker/` validate the combined deployment without starting the tunnel.

```bash
docker compose --env-file observability/.env --env-file observability/.env.operator \
  -f observability/compose.yml -f observability/compose.operator.yml \
  --profile query --profile ingestion config -q
```

After checking site authorization and routes, use the same file, project and
profile arguments with `up -d --build` in place of `config -q`. Verify the
observed Newt peer, actual identity header, Viewer role and rejection of
unlisted identities, forged headers, direct Grafana access and unauthorized
ingestion before opening access. Keep the tunnel stopped on a failed check.

### Verification limits and recovery

`verify-operator.py` recreates Grafana in a disposable project and tests a
simulated peer and allowlist without starting Newt. Use a separate checkout
with the prepared disposable query stack, its own `OBSERVABILITY_DATA_DIR`
and matching `OBSERVABILITY_PROOF_PROJECT`. The fixture uses the example
subnets, which must be free. It cannot verify live DNS, Pangolin policy,
operator permissions or production peer addresses. Separately verify disk
quotas, sustained load and retention on the intended infrastructure.

For console recovery, stop the verified deployment's Newt and operator
services. On an authorized host only, temporarily recreate Grafana with
the auth proxy disabled, local login enabled and a loopback-only recovery
port. Use the private administrator credential from `grafana.local`. Remove
the temporary override and recreate the normal operator configuration.
Confirm the recovery port is gone and direct access is denied before
resuming the tunnel.

## Disposable checks for maintainers

Run [the recovery and registered load exercises](../../docs/operations/observability-validation.md#disposable-ci-workloads) from the repository root. The runner creates a separate project and temporary credentials. It needs Docker-accessible scratch space, including an extra copy for a cold restore. It never needs the operator's production environment file. Use the [consumer guide](../../docs/getting-started/observability.md#register-a-server-and-browser) for client enrollment and the [release checklist](../../docs/operations/ci-publication.md#telemetry-release-evidence) for a published version.
