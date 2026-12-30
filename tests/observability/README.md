# OpenTelemetry SDK trials

These loopback tests compare the stock SDKs and the Wallow integrations.
Run them before upgrading either SDK or replacing an adapter. See the
[host contract](../../docs/development/telemetry-contract.md) for the runtime configuration.

## Reproduce

From the repository root with Node 24, pnpm and .NET 11 installed, run the following.

```sh
pnpm install --frozen-lockfile
pnpm --filter ./packages/telemetry exec vitest run --project node
dotnet test api/tests/Wallow.Api.Tests --filter 'FullyQualifiedName~OtlpSdkTests|FullyQualifiedName~TelemetryExportTests|FullyQualifiedName~TelemetryConfigurationTests'
```

Use a clean test environment without injected auto-instrumentation or exporter
settings. The receivers bind ephemeral loopback ports. They retain decoded test
records, byte counts, timestamps, content types and synthetic instance markers.
Never put credentials or real customer data in `cases.json`.

For dashboard checks, run `python3 docker/observability/verify-dashboard-queries.py`
with Docker. It starts an isolated LGTM container, evaluates the actual PromQL
with promtool and sends synthetic records to Loki. The separate browser consumer
checks Grafana with the saved defaults before applying a URL filter.

For a local allocation comparison, run the benchmark in Release. The benchmark
uses the in-process toolchain because the pinned BenchmarkDotNet validator
does not recognize .NET 11 for a separate job. Increase the iteration count
on an idle host before comparing timings.

```sh
dotnet run -c Release --project api/tests/Benchmarks -- \
  --filter '*TelemetryPayloadBenchmarks*' --launchCount 1 --warmupCount 1 \
  --iterationCount 3 --invocationCount 64 --unrollFactor 1
```

The benchmark compares copying and reusing a prebuilt buffer with serializing a
generated protobuf message at the same size budget. It does not measure an SDK's
internal serializer, network throughput or end-to-end latency.

## What the fixture establishes

The reference operation handles 15 requests and runs one independent job. Before the SDK migration the
legacy Node sender made 16 trace and 16 metric POSTs, including a metric for
the job. A trusted unsampled incoming parent also produced spans in that path.
The SDK trial checks parent handling independently from the sampled burst.
Each SDK sends the 16 sampled spans in one trace request. The histogram
has 15 observations in one metric request. One additional log request carries
a typed attempt number and the active trace and span IDs. Shutdown is part of
the test. The legacy comparison has logging disabled.

The JS trial pins the SDK family already used by the workspace dependencies.
It uses the Node SDK and OTLP/HTTP protobuf exporters at 0.223.3, the trace and
metric SDKs at 2.12.2, the logs SDK at 0.223.3 and API 1.9.1. The .NET trial
uses the existing 1.22.0 exporter. The JS log API, SDK and exporters use versioned
experimental packages. The tests use the supported `@opentelemetry/sdk-trace`
import and explicit processors. Keep one provider owner per process.

## What to use from each SDK

| Responsibility        | Node                                                                | .NET                                                                        | Decision for Wallow                                                                                                                                                                 |
| --------------------- | ------------------------------------------------------------------- | --------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Identity and sampling | NodeSDK, resource attributes, active contexts, parent-based sampler | ActivitySource, resource builder, parent-based sampler                      | Use SDK providers and propagators. Keep origin and parent trust decisions in the host.                                                                                              |
| HTTP and job signals  | Histogram, SERVER and INTERNAL spans, correlated log records        | Meter histogram, server and internal activities, structured ILogger records | Replace manual OTLP models and the span-derived duration gauges. Check automatic ASP.NET metrics to prevent duplicates.                                                             |
| Wire format           | Three official protobuf exporters                                   | Official OTLP exporter for all three signals                                | Use the SDK codecs. Both trials verified explicit signal paths, a synthetic instance header and uncompressed protobuf on shutdown. Keep JSON support in the interoperability tests. |
| Batching              | Batch processors and a periodic metric reader                       | Batch processors and a periodic metric reader                               | Retire per-record sends after enforcing admission and reporting loss. Update gauge consumers with the producers.                                                                    |

## Delivery behavior to account for

Both receivers exercise each signal independently. For partial success they use
the OTLP response for that signal with one rejected span, log record or metric
point. For throttling the first request of each signal receives HTTP 429 with
a one-second Retry-After. For a stall the receiver withholds the response
and watches for a client disconnect.

| Capability          | Node                                                                                      | .NET                                                                                           | Implication                                                                                                                   |
| ------------------- | ----------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- |
| Request budget      | Count limits on span and log processors. The metric reader's point limit is experimental. | Configurable `MaxRequestSizeBytes`, default 64 MiB.                                            | Use native limits first. Test the largest permitted record and the encoded batch.                                             |
| Shared queue budget | Missing across the three providers                                                        | Missing across the three providers                                                             | Wallow still needs to enforce its 8 MiB total, counting records being sent as well as queued records.                         |
| Partial success     | Flush or shutdown completes. No accepted count is returned.                               | No rejected count is returned by the drain operation.                                          | Never replay a partially accepted batch. Require independent accounting before crediting delivery.                            |
| Throttling          | One retry per signal with the same decoded payload after the requested delay.             | One attempt per signal by default. In-memory retry is opt-in and experimental in this version. | Choose one retry owner. Verify deadlines and overload behavior at the real gateway.                                           |
| Stalled receiver    | Trace flush rejects. Log and metric shutdown can resolve despite a timeout.               | The processor can finish draining even when the HTTP operation times out.                      | Distinguish drain completion from delivery. Retest host cancellation, shutdown during retries and fatal exits at the gateway. |

In the Node trace trial, a full batch can leave the processor queue before
`provider.forceFlush()` starts. Waiting for the provider alone occasionally exposed
only two of three requests to the test. Awaiting the exporter's public
`forceFlush()` as well drains requests already in flight. Use that distinction
when defining the host flush deadline.

The oversized fixtures use 130 spans with eight 1 KiB attributes apiece,
130 logs with 8 KiB payloads and 130 distinct counter points with 8 KiB
attribute values. The receiver accepts large requests to measure the producer.
These high-cardinality attributes are for testing only.

| Configuration                                          | Traces                  | Logs                      | Metrics                                      |
| ------------------------------------------------------ | ----------------------- | ------------------------- | -------------------------------------------- |
| Node defaults                                          | Over 1 MiB              | Over 1 MiB                | Over 1 MiB                                   |
| Node batches of 64                                     | 130 spans in 3 requests | 130 records in 3 requests | 130 points in 3 requests                     |
| .NET defaults                                          | Over 1 MiB              | Over 1 MiB                | Over 1 MiB                                   |
| .NET with a 1 MiB ceiling                              | Entire batch lost       | Entire batch lost         | Automatically split at point boundaries      |
| .NET with the ceiling and 64-item span and log batches | 130 spans in 3 requests | 130 records in 3 requests | All 130 points preserved by native splitting |

Each smaller request stayed under 1 MiB. Select production batch sizes using
the measured worst-case encoded record size and the available memory budget.
Resource attributes, span links, events and log bodies can all change encoded
size. The two instance markers exercise distinct identities. Concurrent writers,
delayed data, loss under load and recovery still require the storage tests.

## Dashboard acceptance cases

The query proof evaluates the saved dashboard expressions against one fast 200
and one slow 500, 100 successes with no error series, 4xx-only failures,
an idle counter and missing samples. It injects other services and environments
to verify filtering. Check the bare application dashboard and a filtered view.
The bundled Grafana provider must have the `prometheus` datasource UID.

| Traffic                                     | Error fraction | Availability | HTTP activity |
| ------------------------------------------- | -------------- | ------------ | ------------- |
| One 200 and one 500                         | 50%            | 50%          | Active        |
| 100 successes                               | 0%             | 100%         | Active        |
| Three 200s and one 400                      | 25%            | 100%         | Active        |
| No increments and a recent target heartbeat | Unknown        | Unknown      | Idle          |
| No samples                                  | Unknown        | Unknown      | Unknown       |

Availability counts 5xx responses against the 99.9% objective. A 50% 5xx
share uses the budget at 500 times the allowed rate. HTTP activity requires
two counter samples and a target heartbeat in the last 120 seconds. Review
that interval if the collection cadence changes.

## What stays in Wallow

The host integrations, registration and privacy checks, browser relay, bounded crash handling and operator counters remain. The SDKs create the context and signals. Adapters enforce admission, bounded delivery, response classification and shutdown. The legacy independent exporters and the private logger's HTTP/JSON sender have been removed.

## Decoder provenance

The eight v1 definitions in `otlp/opentelemetry/proto` come from
[opentelemetry-proto v1.12.0](https://github.com/open-telemetry/opentelemetry-proto/tree/v1.12.0/opentelemetry/proto).
Only trailing whitespace in upstream comments was trimmed. The upstream
license is in `otlp/LICENSE`. Update common, resource, trace, logs,
metrics and the three collector services together. JS loads the same schemas
that Grpc.Tools compiles into internal message types. The gateway and ServiceDefaults
also use these definitions to classify acknowledgements. Copy the definitions and props
during container builds before restore.

- [OpenTelemetry JS Node SDK](https://open-telemetry.github.io/opentelemetry-js/modules/_opentelemetry_sdk-node.html)
- [OpenTelemetry .NET exporter limits and retry options for version 1.22.0](https://github.com/open-telemetry/opentelemetry-dotnet/blob/core-1.22.0/src/OpenTelemetry.Exporter.OpenTelemetryProtocol/README.md)
- [OTLP partial success and retry rules](https://opentelemetry.io/docs/specs/otlp/)
