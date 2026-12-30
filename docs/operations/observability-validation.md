# Observability validation and recovery

Use synthetic data in a disposable installation. A successful export proves the receiver acknowledged it. Verify the same event independently in a store. Keep operator keys, header maps, environment files and raw payloads out of evidence.

## Quick checks from the repository root

```sh
python3 scripts/ci/observability-compose.py --live
python3 docker/observability/verify-dashboard-queries.py
pnpm --filter './apps/wallow-*' --parallel build
python3 scripts/ci/observability-hosts.py --seconds 5
scripts/ci/observability-recovery.sh --quota-only
```

The archive check generates its own secrets. It tests all three selector values with Caddy, Pangolin and host ingress, then starts only the two bundled observability services. The built-host check runs real Nitro entry points with an authenticated loopback receiver, closes each worker and inspects delivered signal paths. The optional rate exercise uses a successful synthetic API dependency and no user sessions.

### Initial measurements

These short probes on a shared four-CPU development machine overlapped compiler jobs. Each rate was scheduled for five seconds with up to 16 concurrent requests. Reported throughput includes any time spent draining late requests. The receiver acknowledged uncompressed OTLP locally. This is a proxy smoke test with one Auth process, no browser, no production API and no storage writes.

| Target requests/s | Direct requests/s | Direct p95 ms | Disabled requests/s | Disabled p95 ms |
|---|---|---|---|---|
| 1 | 1.00 | 479 | 1.00 | 265 |
| 5 | 4.99 | 403 | 4.99 | 677 |
| 10 | 7.39 | 2349 | 9.99 | 190 |
| 50 | 16.75 | 2263 | 31.46 | 766 |

All 330 operations per mode returned the expected 204. The high-rate runs missed their target. The sequential runs had different CPU contention, so these numbers cannot isolate exporter cost or establish a supported throughput. Check decoded counts, backlog, CPU and query latency on the intended hardware before selecting production limits.

A separate gateway test used a disposable registry and a synthetic collector. A cold copy and restart preserved the exact rotation acknowledgement and denied revoked and deleted credentials. Of 256 concurrent JSON and protobuf requests, 42 succeeded and 214 received HTTP 429. All five requests from a quiet registration succeeded. The gateway rejected an oversized body with 413 and unsupported compression with 415. With the collector stopped, ingestion returned 503 and management returned 200. This exercise covered gateway state only.

A second run used the pinned Garage, Loki, Tempo, Prometheus and Alloy images with the compiled gateway and a private, memory-backed test volume. Grafana was checked separately in bundled mode. The gateway accepted 40 of 256 burst requests, returned 429 to 216 and served all five quiet requests. The first probe read logs, traces and metrics in 1.679, 0.738 and 0.566 seconds respectively.

| Stopped service | Observed while stopped | Seconds from restart command to successful fresh probe |
|---|---|---|
| Alloy | Ingestion returned 503. Management returned 200. | 30.76 |
| Loki | Only the log read failed. | 41.94 |
| Tempo | Only the trace read failed. | 49.94 |
| Prometheus | Only the metric read failed. | 44.42 |

All four restarts passed on the first post-readiness probe. These elapsed times include Compose, container startup and read checks on the shared machine. They are observations from a single run. They cannot predict a recovery objective on persistent production storage or guarantee delivery during the outage.

After stopping all writers, the same run copied the test volume, recreated the services and read a historical log, an object-store trace and a historical metric. The registry preserved the original rotation acknowledgement and continued rejecting disabled and deleted credentials. A fresh probe reused the restored credential. The interval from the start of the copy to the last successful read was 130.26 seconds. This verifies application-level restoration on disposable storage. It does not simulate a disk or host loss.

## Disposable CI workloads

The Tuesday **Observability proofs** workflow starts independent, uniquely named Docker projects for recovery and registered load. The scheduled browser run uses five requests per second for five minutes. The manual trigger also offers a server failure, two server replicas or a disabled server baseline at 1, 5, 10 or 50 requests per second. For the disabled baseline the API still has its own providers. Build the same candidate once to reproduce a run locally after installing workspace dependencies and Chromium.

```sh
pnpm exec turbo run build --filter=@bc-solutions-coder/telemetry...
export CI_PACKAGE_DIR="$(mktemp -d)"
pnpm --dir packages/telemetry pack --out "$CI_PACKAGE_DIR/telemetry.tgz"
./scripts/check-telemetry-artifact.sh
./scripts/ci/observability-recovery.sh --scenario browser --rate 5 --seconds 300 --summary load.json
./scripts/ci/observability-recovery.sh --summary recovery.json
```

Use new summary filenames for every run. The runner preflights bounded storage pressure, generates local credentials, starts the private services and removes its own project on exit. The consumer run checks a registered server, then uses the Wallow HTTP registration flow with test authentication, a loopback relay and Chromium. A disabled workload skips the browser check. The workflow uploads only selected measurements and pass flags for 14 days. The load summary includes the candidate SHA-256 digest. Disk growth spans browser setup, traffic and teardown on the disposable volume. Raw responses, logs, screenshots, configuration, credentials and registration identifiers stay out of the artifacts.

A green check covers only the selected workload. Compare attempted requests with acknowledged records in their own units. Read [the release checklist](ci-publication.md#telemetry-release-evidence) before deployment. The authenticated UI inquiry is separate. Its cross-app test requires a seeded app with local mail, registered browser capture and a read-only Grafana token. Set `E2E_TELEMETRY_GRAFANA`, `E2E_TELEMETRY_GRAFANA_TOKEN` and `E2E_TELEMETRY_LOCAL_DELIVERY=true` only for that disposable environment. Set `E2E_TELEMETRY_TOPOLOGY=caddy` for direct proxy routing.

## Sustained registered exercise

Prepare a **new** independent stack per `docker/observability/README.md`, with the query and ingestion profiles, private Docker network and empty storage. The external consumer fixture also requires Chromium, Docker, .NET, Node and the package registry. Run only against that isolated project. The test provisions registrations and starts private test proxies on loopback.

```sh
export OBSERVABILITY_PROOF_PROJECT=wallow-245-proof
export OBSERVABILITY_PROOF_NETWORK=wallow-245-proof_storage
export PROOF_STRESS=1 PROOF_RATE=1 PROOF_SECONDS=300
export PROOF_REPLICAS=1 PROOF_BROWSER=0 PROOF_SUCCESS=1
scripts/check-browser-telemetry-consumer.sh
```

Set `OBSERVABILITY_DATA_DIR` to the readable disposable data root to include disk growth. Begin with Grafana's existing 512 MiB ceiling. Repeat each level and inspect results before increasing to 5, 10 and 50 requests/s. Compare `PROOF_REPLICAS=1` and `2`. Set `PROOF_SUCCESS=0` for the expected 500 path and `PROOF_BROWSER=1` for the browser path. Compare the Node-only disabled baseline with `PROOF_DISABLED=1 PROOF_BROWSER=0`. The separate API fixture retains its own provider. The browser harness runs its registration and failure check before measured traffic in enabled mode.

Record achieved rate, request p50/p95/p99, query p95, sampled CPU and peak bytes, producer queue bytes and age, collector queue utilization, refusals, exporter failures, compactions, TSDB series, Loki streams, disk growth and before/after producer counts. Some stores expose no series until the first event. An empty query is unknown. Check container restart and OOM state and reconcile accepted items against store queries. Stop increasing load after any unexplained loss, growing backlog, unresponsive control plane or changed application result. Do not raise the gateway's limits to pass a load test.

## Recovery exercise

```sh
scripts/ci/observability-recovery.sh
python3 docker/observability/verify-retention.py
python3 docker/observability/storage-readiness.py --data-dir /srv/observability
```

Choose a private, Docker-accessible temporary filesystem for the exercise. Set `TMPDIR` to change the default. Leave headroom for images, writable layers and two copies of the data. [Loki 3.7.7](https://github.com/grafana/loki/blob/v3.7.7/pkg/ingester/wal.go) throttles writes at 90% WAL filesystem usage by default. During testing, a full filesystem produced an “Ingester is shutting down” refusal even while the service passed its readiness check. The script now checks that filesystem before probing.

The first command checks declared retention, fills only a 4 MiB disposable tmpfs, creates a random Compose project, generates independent credentials and runs a private fresh-data probe. It exercises JSON and protobuf traffic, concurrent control revisions, a quiet registration and a burst. It stops Alloy and each signal store in turn. Only the affected read should fail when a store is stopped. After restart the test records any missed probes and requires a new successful write and read within three attempts. It then quiesces all writers and copies the disposable storage with numeric owners before recreating containers. The probe compares exact rotation acknowledgements, rejects stale revisions and deleted registrations, verifies disabled credentials and reads the historical metric, log and object-store trace. It also writes a new probe with the restored credential. The temporary backup is deleted on cleanup. The exercise never contacts an existing Wallow project.

Production recovery needs a protected copy of all generated secrets, gateway SQLite state, Garage metadata and objects, local data and matching configuration taken at a consistent point. Stop writers first. Restore into an isolated project, preserve numeric owners, test old data and a new probe, then re-enable writers. Retain the original copy until operator acceptance. A cold copy in the same filesystem cannot protect against disk loss.

The Tempo script tests accelerated deletion separately. Declared retention is 7 days for traces, 14 days for logs and 30 days for metrics, subject to Prometheus's retained-block size limit. WAL, head, index, compaction and backup space need separate headroom. The read-only mount report distinguishes 80% and 90% pressure and exits 2 for unverified enforcement. Check the actual filesystem, hard limits and project mappings on Debian. The tmpfs check proves only the disposable limit. Do not fill a live volume.

A complete release trial also needs the CI application images for `scripts/ci/deployment-smoke.sh`, an authenticated cross-app journey, an independent ingestion check while a separate disposable Wallow project is down, operator SSO, and a real mount and quota audit. Record those outcomes separately from local probes.
