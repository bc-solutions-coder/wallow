#!/usr/bin/env python3
"""Opt-in private write/read probe for the independent observability stack."""
import argparse
import hashlib
import http.client
import http.server
import json
import os
import secrets
import threading
import time
import urllib.error
import urllib.parse
import urllib.request

SERVICE = "wallow-freshness"
APPLICATION = "wallow-operations"
INTERVAL = 60
SIGNALS = ("logs", "traces", "metrics")
MAX_BYTES = 256 * 1024


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


# All destinations are fixed internal names. Ignore host proxy and redirect settings.
client = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())


def call(url, body=None, method=None, headers=None):
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(url, data, {"Content-Type": "application/json", **(headers or {})},
                                     method=method)
    # The first management write may need to initialize the registry. This one-off
    # operation is outside the periodic write/read measurement.
    timeout = 15 if method == "PUT" else 2
    with client.open(request, timeout=timeout) as response:
        payload = response.read(MAX_BYTES + 1)
        if len(payload) > MAX_BYTES:
            raise ValueError("response limit")
        return json.loads(payload) if payload else {}


def provision():
    credential, secret = os.environ["PROBE_CREDENTIAL"].split(".", 1)
    registration = os.environ["PROBE_REGISTRATION"]
    desired = {
        "revision": 1, "clientId": SERVICE, "applicationId": APPLICATION,
        "browserService": SERVICE + "-browser", "serverService": SERVICE,
        "environments": ["synthetic"], "state": "Enabled",
        "credentials": [{"id": credential, "verifier": hashlib.sha256(secret.encode()).hexdigest()}],
    }
    ack = call("http://gateway:8081/control/v1/registrations/" + registration, desired, "PUT",
               {"Authorization": "Bearer " + os.environ["GATEWAY_MANAGEMENT_SECRET"]})
    if ack["Revision"] != 1 or ack["RegistrationId"] != registration:
        raise ValueError("registration not acknowledged")


def payloads(now, trace):
    resource = {"attributes": [{"key": "service.instance.id", "value": {"stringValue": "probe"}}]}
    record = {"traceId": trace, "spanId": secrets.token_hex(8)}
    log = {**record, "timeUnixNano": str(now), "body": {"stringValue": "wallow.probe"}}
    span = {**record, "name": "wallow.probe", "kind": 1, "startTimeUnixNano": str(now - 1000000),
            "endTimeUnixNano": str(now)}
    # A timestamp is a measurement, never a label. The stable series stays bounded.
    point = {"timeUnixNano": str(now), "asInt": str(now // 1000)}
    metric = {"name": "wallow_probe_sequence", "gauge": {"dataPoints": [point]}}
    return {
        "logs": {"resourceLogs": [{"resource": resource, "scopeLogs": [{"logRecords": [log]}]}]},
        "traces": {"resourceSpans": [{"resource": resource, "scopeSpans": [{"spans": [span]}]}]},
        "metrics": {"resourceMetrics": [{"resource": resource, "scopeMetrics": [{"metrics": [metric]}]}]},
    }


def found(signal, now, trace):
    if signal == "logs":
        query = '{service_name="' + SERVICE + '"} | trace_id="' + trace + '"'
        params = {"query": query, "start": now - 1000000, "end": time.time_ns(), "limit": 1}
        result = call("http://loki:3100/loki/api/v1/query_range?" + urllib.parse.urlencode(params))
        return any(line[1] == "wallow.probe" for stream in result["data"]["result"] for line in stream["values"])
    if signal == "traces":
        result = call("http://tempo:3200/api/traces/" + trace)
        return any(span["name"] == "wallow.probe" for batch in result.get("batches", result.get("resourceSpans", []))
                   for scope in batch["scopeSpans"] for span in scope["spans"])
    query = 'wallow_probe_sequence{service_name="' + SERVICE + '",instance="probe"}'
    result = call("http://prometheus:9090/api/v1/query?" + urllib.parse.urlencode({"query": query}))
    return any(float(row["value"][1]) == now // 1000 for row in result["data"]["result"])


# Failures must be independently visible even when the gateway itself is unavailable.
ERRORS = (OSError, http.client.HTTPException, urllib.error.URLError, ValueError, TypeError, KeyError, IndexError, AttributeError)


def measure():
    trace = secrets.token_hex(16)
    now = time.time_ns()
    headers = {"Authorization": "Bearer " + os.environ["PROBE_CREDENTIAL"],
               "X-Wallow-Environment": "synthetic", "X-Wallow-Release": "1"}
    deadline = time.monotonic() + 40
    pending = {}
    outcome = {}
    for signal, data in payloads(now, trace).items():
        started = time.monotonic()
        try:
            ack = call("http://gateway:8080/v1/" + signal, data, headers=headers)
            if ack.get("partialSuccess"):
                outcome[signal] = "partial"
            else:
                pending[signal] = started
        except ERRORS:
            outcome[signal] = "write"
    while pending and time.monotonic() < deadline:
        for signal in list(pending):
            try:
                if found(signal, now, trace):
                    outcome[signal] = round(time.monotonic() - pending.pop(signal), 3)
            except ERRORS:
                pass
        if pending:
            time.sleep(1)
    return {**outcome, **{signal: "read" for signal in pending}}


def update(previous, outcome, now):
    state = {}
    for signal, result in outcome.items():
        record = previous.get(signal, {})
        if isinstance(result, str):
            state[signal] = {**record, "consecutive_failures": record.get("consecutive_failures", 0) + 1,
                             "last_attempt_timestamp_seconds": now}
        else:
            state[signal] = {"last_success_timestamp_seconds": now, "last_attempt_timestamp_seconds": now,
                             "time_to_query_seconds": result, "consecutive_failures": 0}
    return state


class Metrics(http.server.BaseHTTPRequestHandler):
    state = {}

    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path != "/metrics":
            self.send_error(404)
            return
        body = "".join(f'wallow_freshness_{name}{{signal="{signal}"}} {value}\n'
                       for signal, series in self.state.items() for name, value in series.items()).encode()
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; version=0.0.4")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--once", action="store_true")
    action.add_argument("--provision", action="store_true")
    args = parser.parse_args()
    if args.provision:
        provision()
        print("Freshness registration acknowledged")
        return
    if "GATEWAY_MANAGEMENT_SECRET" in os.environ:
        raise SystemExit("Only provisioning may use a management secret")
    if args.once:
        outcome = measure()
        print(json.dumps(outcome))
        if any(isinstance(value, str) for value in outcome.values()):
            raise SystemExit(1)
        return
    with http.server.HTTPServer(("0.0.0.0", 9091), Metrics) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        while True:
            start = time.monotonic()
            outcome = measure()
            Metrics.state = update(Metrics.state, outcome, time.time())
            print(json.dumps(outcome), flush=True)
            time.sleep(max(0, INTERVAL - (time.monotonic() - start)))


if __name__ == "__main__":
    try:
        main()
    except ERRORS as error:
        raise SystemExit("Freshness check failed: " + type(error).__name__) from None
