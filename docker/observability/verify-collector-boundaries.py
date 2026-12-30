#!/usr/bin/env python3
"""Verify private collector authentication and fail-closed attribution over HTTP."""
import json
import os
import time
import urllib.error
import urllib.request


BASE = "http://alloy:4318/v1/"


def post(endpoint, body, headers=None):
    request = urllib.request.Request(endpoint, json.dumps(body).encode(),
                                     {"Content-Type": "application/json", **(headers or {})})
    with urllib.request.urlopen(request, timeout=10) as response:
        return response.status


def filtered_items():
    with urllib.request.urlopen("http://alloy:12345/metrics", timeout=10) as response:
        lines = response.read().decode().splitlines()
    return {item: sum(float(line.rsplit(" ", 1)[1]) for line in lines
                      if line.startswith("otelcol_processor_filter_" + item + "_filtered_total{"))
            for item in ("logs", "spans", "datapoints")}


for endpoint in (BASE + "logs", BASE + "traces", BASE + "metrics", "http://alloy:12347/collect"):
    try:
        post(endpoint, {})
        raise AssertionError("Collector accepted an unauthenticated request")
    except urllib.error.HTTPError as error:
        assert error.code == 401, (endpoint, error.code)

# Repeating a key must not leave a second, client-supplied copy after sanitization.
attributes = [{"key": "__trusted_" + field, "value": {"stringValue": "forged"}}
              for field in ["service", "environment", "application", "release"] * 2]
now = time.time_ns()
log = {"timeUnixNano": str(now), "body": {"stringValue": "unattributed"}, "attributes": attributes}
span = {"name": "unattributed", "traceId": "1" * 32, "spanId": "2" * 16, "attributes": attributes,
        "startTimeUnixNano": str(now - 1000000), "endTimeUnixNano": str(now)}
point = {"timeUnixNano": str(now), "asInt": "1", "attributes": attributes}
metric = {"name": "unattributed", "gauge": {"dataPoints": [point]}}
batches = {
    "logs": {"resourceLogs": [{"scopeLogs": [{"logRecords": [log]}]}]},
    "traces": {"resourceSpans": [{"scopeSpans": [{"spans": [span]}]}]},
    "metrics": {"resourceMetrics": [{"scopeMetrics": [{"metrics": [metric]}]}]},
}
headers = {"Authorization": "Bearer " + os.environ["GATEWAY_COLLECTOR_SECRET"],
           "X-Wallow-Registration": "partial"}
before = filtered_items()
for route, payload in batches.items():
    assert post(BASE + route, payload, headers) == 200
for attempt in range(10):
    after = filtered_items()
    if all(after[key] >= count + 1 for key, count in before.items()):
        break
    time.sleep(0.25)
else:
    raise AssertionError(("Incomplete trusted metadata passed through", before, after))
print("PASS: private auth required and incomplete attribution dropped for all three signals")
