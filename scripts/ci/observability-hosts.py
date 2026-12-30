#!/usr/bin/env python3
"""Smoke the built Nitro apps with a temporary authenticated OTLP/HTTP receiver."""
import argparse
import concurrent.futures
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import secrets
import socket
import subprocess
import tempfile
from threading import Thread
import time
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
secret = "fixture." + secrets.token_hex(24)
marker = secrets.token_hex(20)
received = []


class Receiver(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        # The loopback API fixture shares the receiver port. Export credentials must never
        # travel with an application request, even when those destinations have one origin.
        self.send_response(401 if self.headers.get("authorization") else 204)
        self.end_headers()

    def do_POST(self):
        body = self.rfile.read(int(self.headers["Content-Length"]))
        valid = self.headers.get("authorization") == "Bearer " + secret
        if self.headers.get("x-wallow-release") is not None or self.path == "/faro":
            valid = valid and self.headers.get("x-wallow-release") == "probe-1" and self.headers.get("x-wallow-environment") == "test"
        received.append((self.path, self.headers.get("Content-Type"), body, valid))
        self.send_response(200 if valid else 401)
        self.send_header("Content-Type", "application/x-protobuf")
        self.end_headers()


def benchmark(origin, mode, seconds):
    def operation():
        start = time.perf_counter()
        with urllib.request.urlopen(origin + "/v1/fixture", timeout=15) as response:
            assert response.status == 204
        return (time.perf_counter() - start) * 1000

    operation()
    with concurrent.futures.ThreadPoolExecutor(max_workers=16) as pool:
        for rate in (1, 5, 10, 50):
            start = time.perf_counter()
            pending = []
            for i in range(rate * seconds):
                time.sleep(max(0, start + i / rate - time.perf_counter()))
                pending.append(pool.submit(operation))
            latencies = sorted(job.result() for job in pending)
            time.sleep(max(0, start + seconds - time.perf_counter()))
            elapsed = time.perf_counter() - start
            print(json.dumps(dict(mode=mode, requests=len(pending), target=rate,
                                  rps=round(len(pending)/elapsed, 2),
                                  p50_ms=round(latencies[len(pending)//2], 2),
                                  p95_ms=round(latencies[int((len(pending)-1)*.95)], 2))), flush=True)


def exercise(service, mode, endpoint, headers, seconds=0):
    with socket.socket() as port:
        port.bind(("127.0.0.1", 0))
        number = str(port.getsockname()[1])
    origin = "http://127.0.0.1:" + number
    env = dict(PATH=os.environ["PATH"], HOST="127.0.0.1", PORT=number, NODE_ENV="production",
               OTEL_EXPORTER_OTLP_ENDPOINT=endpoint, WALLOW_OTLP_HEADERS_FILE=str(headers),
               OTEL_SERVICE_NAME=service, COOKIE_PASSWORD=secrets.token_hex(32),
               OIDC_REDIRECT_URI=origin + "/bff/callback", OIDC_CLIENT_SECRET=secrets.token_hex(32),
               OIDC_CLIENT_ID="smoke", BFF_API_BASE_URL=endpoint, OIDC_ISSUER=endpoint, OIDC_POST_LOGOUT_REDIRECT_URI=origin + "/",
               WALLOW_API_INTERNAL_URL=endpoint)
    if mode == "registered":
        env.pop("OTEL_EXPORTER_OTLP_ENDPOINT")
        env.pop("WALLOW_OTLP_HEADERS_FILE")
        env.update(WALLOW_TELEMETRY_ENDPOINT=endpoint, WALLOW_TELEMETRY_CREDENTIAL=secret,
                   WALLOW_TELEMETRY_PUBLIC_ORIGIN=origin, WALLOW_TELEMETRY_RELEASE="probe-1",
                   WALLOW_TELEMETRY_ENVIRONMENT="test")
    if mode == "disabled":
        env["OTEL_SDK_DISABLED"] = "true"
    if mode == "logs":
        env.update(OTEL_TRACES_EXPORTER="none", OTEL_METRICS_EXPORTER="none")
    received.clear()
    with tempfile.TemporaryFile() as output:
        process = subprocess.Popen(["node", ".output/server/index.mjs"], cwd=ROOT / "apps" / service,
                                   stdout=output, stderr=output, env=env)
        try:
            for _ in range(300):
                if process.poll() is not None:
                    raise RuntimeError("Production entry point exited before serving a request")
                try:
                    with urllib.request.urlopen(origin + "/health", timeout=5) as response:
                        if response.status == 200:
                            break
                except urllib.error.HTTPError:
                    raise
                except OSError:
                    time.sleep(0.1)
            else:
                raise RuntimeError("Startup timed out")
            if mode == "registered":
                url = origin + ("/telemetry" if service == "wallow-auth" else "/bff/telemetry")
                with urllib.request.urlopen(url, timeout=15) as response:
                    cookie = response.headers["Set-Cookie"].split(";")[0]
                    handshake = json.load(response)
                assert set(handshake) == {"context"} and secret not in handshake["context"]
                event = dict(message="probe.browser", level="info", timestamp="2026-01-01T00:00:00.000Z",
                             context={"email":marker})
                for source, expected in [("https://other.example",403),(origin,204)]:
                    payload = json.dumps(dict(**handshake, logs=[event])).encode()
                    request = urllib.request.Request(url,payload,{"Content-Type":"application/json",
                                                                   "Cookie":cookie, "Origin":source})
                    try:
                        with urllib.request.urlopen(request, timeout=15) as response:
                            assert response.status == expected
                    except urllib.error.HTTPError as error:
                        assert error.code == expected
            if seconds:
                benchmark(origin, mode, seconds)
            # Use a missing route to exercise SSR without application credentials or a real backend.
            try:
                urllib.request.urlopen(origin + "/absent-probe?private=" + marker, timeout=20).close()
            except urllib.error.HTTPError as error:
                assert error.code == 404, error.code
            event = dict(ts="2026-01-01T00:00:00.000Z", level="warn", event="probe.delivery",
                         attrs=dict(note=marker))
            path = "/logs" if service == "wallow-auth" else "/bff/logs"
            request = urllib.request.Request(origin + path, json.dumps(dict(events=[event])).encode(),
                                             {"Content-Type": "application/json", "Origin": origin})
            with urllib.request.urlopen(request, timeout=15) as response:
                assert response.status in (200, 202, 204)
        finally:
            process.terminate()
            try:
                process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
                raise
        output.seek(0)
        assert secret.encode() not in output.read()
    expected = {"registered": {"traces", "logs", "metrics"}, "direct": {"traces", "logs", "metrics"}, "logs": {"logs"}, "disabled": set()}[mode]
    paths = {path for path, *_ in received}
    print(service, mode, sorted(paths), flush=True)
    expected_paths = {"/v1/" + signal for signal in expected}
    if mode == "registered":
        expected_paths.add("/faro")
        assert sum(path == "/faro" for path, *_ in received) == 1
    assert paths == expected_paths
    for path, content, body, valid in received:
        assert valid and marker.encode() not in body and secret.encode() not in body
        if path == "/faro":
            assert content.startswith("application/json") and b"probe.browser" in body
        else:
            assert content == "application/x-protobuf" and service.encode() in body
    expected_logs = 0 if mode == "disabled" else 1
    assert sum(body.count(b"probe.delivery") for _, _, body, _ in received) == expected_logs


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--seconds", type=int, default=0, help="Also exercise the auth proxy at 1, 5, 10 and 50 requests/s in direct and disabled modes")
args=parser.parse_args()
if not 0 <= args.seconds <= 300:
    parser.error("Choose 0 to 300 seconds per rate")
with tempfile.TemporaryDirectory() as tmp, ThreadingHTTPServer(("127.0.0.1", 0), Receiver) as collector:
    headers = Path(tmp) / "headers.json"
    headers.write_text(json.dumps(dict(Authorization="Bearer " + secret)))
    Thread(target=collector.serve_forever, daemon=True).start()
    try:
        for host in ("wallow-auth", "wallow-web"):
            for selection in ("registered", "direct", "logs", "disabled"):
                exercise(host, selection, f"http://127.0.0.1:{collector.server_port}", headers,
                         args.seconds if host == "wallow-auth" and selection in ("direct", "disabled") else 0)
    finally:
        collector.shutdown()
