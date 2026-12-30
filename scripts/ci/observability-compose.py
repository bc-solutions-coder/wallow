#!/usr/bin/env python3
"""Exercise the released deployment bundle. --live starts only the two private telemetry services."""
import argparse
import base64
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[2]
APPS = ("wallow-api", "wallow-auth", "wallow-web")
REMOTE = "https://collector.example.org:4318"
PROJECT = "wallowproof" + secrets.token_hex(6)


def run(cwd, *args, fail=False, data=None):
    result = subprocess.run(args, cwd=cwd, input=data, capture_output=True, text=True, timeout=900,
                            env={k: v for k, v in os.environ.items() if k in ("PATH", "HOME", "USER")
                                 or k.startswith("DOCKER_")})
    # Compose's JSON and stderr can contain resolved secrets.
    if bool(result.returncode) != fail:
        raise RuntimeError(f"Unexpected exit {result.returncode} for {args[:2]}")
    return result.stdout


def select(directory, template, **settings):
    for key, value in settings.items():
        template, count = re.subn(r"^" + key + "=.*$", key + "=" + value, template, flags=re.M)
        assert count == 1, key
    (directory / ".env.production").write_text(template)
    return template


def matrix(directory):
    root = directory.parent
    env = (directory / ".env.production").read_text()
    template = select(directory, env, COMPOSE_PROJECT_NAME=PROJECT, VERSION="1.0.0",
                      SMTP_PASSWORD=secrets.token_hex(24), SMTP_HOST="mail.invalid", GRAFANA_PORT="0")
    cli = ["docker", "compose", "--env-file", ".env.production"]
    for mode, endpoint in [("disabled", None), ("centralized", REMOTE), ("bundled", "http://alloy:4318")]:
        select(directory, template, OBSERVABILITY_MODE=mode, OTEL_EXPORTER_OTLP_ENDPOINT=REMOTE)
        run(root, "./wallow", "check")
        for edge in ("direct", "pangolin", "external"):
            profile = ["--profile", edge] if edge != "external" else []
            config = json.loads(run(directory, *cli, *profile, "config", "--format", "json"))
            services = config["services"]
            assert config["name"] == PROJECT
            assert ("caddy" in services) == (edge == "direct")
            assert ("newt" in services) == (edge == "pangolin")
            assert ("alloy" in services) == ("grafana-lgtm" in services) == (mode == "bundled")
            for app in APPS:
                values = services[app]["environment"]
                assert values.get("OTEL_EXPORTER_OTLP_ENDPOINT") == endpoint, (app, mode)
                if endpoint:
                    assert values["OTEL_SERVICE_NAME"] == app
                    assert values["OTEL_EXPORTER_OTLP_PROTOCOL"] == "http/protobuf"
                else:
                    assert values["OTEL_SDK_DISABLED"] == "true"
                if mode == "centralized":
                    assert any(v["target"] == values["WALLOW_OTLP_HEADERS_FILE"] and v["read_only"]
                               for v in services[app]["volumes"])
            if mode == "bundled":
                gf = services["grafana-lgtm"]
                assert gf["ports"][0]["host_ip"] == "127.0.0.1"
                assert gf["environment"]["GF_AUTH_ANONYMOUS_ENABLED"] == "false"
                assert len(gf["volumes"]) == 2
    for mode, settings in [("typo", {}), ("centralized", {}), ("bundled", {"GF_ADMIN_PASSWORD": ""})]:
        select(directory, template, OBSERVABILITY_MODE=mode, **settings)
        run(directory, *cli, "config", "-q", fail=True)
        run(root, "./wallow", "check", fail=True)
    for endpoint in ("http://remote.example.org", REMOTE + "/v1/logs", "https://user:secret@example.org"):
        select(directory, template, OBSERVABILITY_MODE="centralized", OTEL_EXPORTER_OTLP_ENDPOINT=endpoint)
        run(root, "./wallow", "check", fail=True)
    select(directory, template + "\nWALLOW_OBSERVABILITY=true\n")
    run(root, "./wallow", "check", fail=True)
    select(directory, template, OBSERVABILITY_MODE="bundled")
    print("Verified release archive, nine deployment combinations and invalid settings", flush=True)
    return cli


def live(directory, cli):
    password = re.search(r"^GF_ADMIN_PASSWORD=(.+)$", (directory / ".env.production").read_text(), re.M)[1]
    auth = "Basic " + base64.b64encode(("admin:" + password).encode()).decode()
    def compose(*args, **kwargs):
        return run(directory, *cli, *args, **kwargs)

    def query(path, anonymous=False):
        req = urllib.request.Request(origin + "/api/" + path, headers={} if anonymous else {"Authorization": auth})
        with urllib.request.urlopen(req, timeout=8) as response:
            return json.load(response)

    def push(signal, payload):
        body = json.dumps(payload, ensure_ascii=True)
        raw = (f"POST /v1/{signal} HTTP/1.1\r\nHost: alloy:4318\r\nContent-Type: application/json\r\n"
               f"Connection: close\r\nContent-Length: {len(body)}\r\n\r\n" + body)
        response = compose("exec", "-T", "alloy", "/bin/bash", "-ec",
                           "exec 3<>/dev/tcp/alloy/4318; cat >&3; cat <&3", data=raw)
        assert "200 OK" in response, signal

    try:
        compose("up", "--no-deps", "-d", "--wait", "--wait-timeout", "180", "alloy", "grafana-lgtm")
        origin = "http://" + compose("port", "grafana-lgtm", "3000").strip()
        try:
            query("search", True)
            raise AssertionError("Grafana permits anonymous search")
        except urllib.error.HTTPError as error:
            assert error.code == 401
        db = {s["type"]: "datasources/proxy/uid/" + s["uid"] + "/" for s in query("datasources")}
        expected = {json.loads(p.read_text())["uid"] for p in (directory / "grafana/dashboards").glob("*.json")}
        assert len(expected) == 4 and expected <= {d["uid"] for d in query("search?type=dash-db")}
        marker = "wallow.probe." + secrets.token_hex(6)
        private = secrets.token_hex(16)
        def attribute(key, value):
            return dict(key=key, value=dict(stringValue=value))
        resource = dict(attributes=[attribute("service.name", "wallow-proof"), attribute("host.name", private)])
        ids = dict(traceId=secrets.token_hex(16), spanId=secrets.token_hex(8))
        now = time.time_ns()
        record = dict(**ids, timeUnixNano=str(now), severityNumber=9, body=dict(stringValue=marker),
                      attributes=[attribute("cookie", private)])
        span = dict(**ids, name=marker, kind=2, startTimeUnixNano=str(now-10000000), endTimeUnixNano=str(now),
                    attributes=[attribute("url.query", private)])
        point = dict(timeUnixNano=str(now), asDouble=42, attributes=[attribute("user.id", private)])
        metric = dict(name="wallow_compose_probe", gauge=dict(dataPoints=[point]))
        push("logs", dict(resourceLogs=[dict(resource=resource, scopeLogs=[dict(logRecords=[record])])]))
        push("traces", dict(resourceSpans=[dict(resource=resource, scopeSpans=[dict(spans=[span])])]))
        push("metrics", dict(resourceMetrics=[dict(resource=resource, scopeMetrics=[dict(metrics=[metric])])]))
        log_query = urllib.parse.urlencode(dict(query='{service_name="wallow-proof"} |= "'+marker+'"',
                                               start=str(now-60000000000), end=str(now+60000000000)))
        pending = {"loki": ("loki/api/v1/query_range?"+log_query, marker),
                   "prometheus": ("api/v1/query?query=wallow_compose_probe", '"42"'),
                   "tempo": ("api/traces/" + ids["traceId"], marker)}
        for _ in range(45):
            for backend, (path, match) in list(pending.items()):
                try:
                    result = json.dumps(query(db[backend] + path))
                except (urllib.error.URLError, TimeoutError):
                    continue
                assert private not in result, backend
                if match in result:
                    del pending[backend]
            if not pending:
                print("Verified anonymous 401, four dashboards and filtered logs, traces and metrics")
                return
            time.sleep(2)
        raise RuntimeError(f"No fresh data from {list(pending)}")
    finally:
        compose("down", "-v")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--live", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        run(ROOT, "scripts/deployment-bundle.sh", str(root / "bundle.tgz"))
        run(root, "tar", "xzf", "bundle.tgz")
        run(root, "./wallow", "init", "demo.example.org")
        directory = root / "docker"
        cli = matrix(directory)
        if args.live:
            live(directory, cli)
