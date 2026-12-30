"""Allow only known numeric measurements into downloadable proof summaries."""
import math

SIGNALS = ("logs", "traces", "metrics")
COUNTS = ("attempted", "accepted", "rejected", "dropped", "unknown")


def numbers(record, keys):
    return {key: value for key in keys if type(value := record.get(key)) in (float, int)
            and math.isfinite(value)}


def burst(record):
    return {**numbers(record, ("requests", "quiet_successes", "p95_seconds", "max_control_seconds",
                              "max_ingestion_seconds", "body_limit_status", "compression_status")),
            "statuses": numbers(record["statuses"], ("200", "429"))}


def sustained(record, project):
    result = numbers(record, ("requests", "seconds", "rate", "elapsedMs", "replicas",
                              "queryP95Ms", "diskGrowthBytes"))
    result["latencyMs"] = numbers(dict(zip(("p50", "p95", "p99"), record["latencyMs"], strict=True)),
                                  ("p50", "p95", "p99"))
    peaks = record["peaks"]
    result["peaks"] = numbers(peaks, ("queueBytes", "oldestMs", "collectorQueueRatio"))
    for service in ("garage", "alloy", "loki", "tempo", "prometheus", "grafana", "gateway"):
        for measure in ("bytes", "cpuPercent"):
            key = f"{project}-{service}-1.{measure}"
            sample = numbers(peaks, [key])
            if sample:
                result["peaks"][f"{service}.{measure}"] = sample[key]
    for phase in ("before", "after"):
        # No series is unknown. Preserve it as null rather than reporting zero.
        result[phase] = {}
        for key in ("compactions", "series", "streams", "refusals", "failed"):
            samples = record[phase][key]
            result[phase][key] = numbers({"v": samples[0]}, ["v"]).get("v") if samples else None
    for phase in ("baseline", "producers"):
        result[phase] = []
        for replica in record[phase]:
            delivery = replica["delivery"]
            result[phase].append({
                **numbers(delivery, ("queuedBytes", "oldestAgeMs")),
                "relay": numbers(replica.get("relay") or {}, ("accepted", "failed", "rejected", "dropped")),
                **{signal: numbers(delivery["signals"][signal], COUNTS) for signal in SIGNALS},
            })
    return result
