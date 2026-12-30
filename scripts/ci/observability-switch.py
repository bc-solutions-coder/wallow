#!/usr/bin/env python3
"""Verify deployed images after a mode-only switch in deployment-smoke.sh."""
import base64
import json
from pathlib import Path
import re
import subprocess
import sys
import time
import urllib.parse
import urllib.request

services = ("wallow-api", "wallow-web", "wallow-auth")
env = Path("docker/.env.production").read_text()
admin = re.search(r"^GF_ADMIN_PASSWORD=(.*)$", env, re.M)[1]
port = re.search(r"^GRAFANA_PORT=(.*)$", env, re.M)[1]
auth = "Basic " + base64.b64encode(("admin:" + admin).encode()).decode()


def query(path):
    request = urllib.request.Request(f"http://127.0.0.1:{port}/api/{path}", headers={"Authorization": auth})
    with urllib.request.urlopen(request, timeout=5) as response:
        return json.load(response)


if sys.argv[1] == "bundled":
    uid = next(s["uid"] for s in query("datasources") if s["type"] == "prometheus")
    path = f"datasources/proxy/uid/{uid}/api/v1/query?" + urllib.parse.urlencode({
        "query": "sum by (job) (http_server_request_duration_seconds_count) > 0"})
    for _ in range(60):
        values = query(path)["data"]["result"]
        jobs = {v["metric"].get("job", "").split("/")[-1] for v in values}
        if set(services) <= jobs:
            break
        time.sleep(2)
    else:
        raise SystemExit("Missing HTTP observations from bundled application images")
elif sys.argv[1] == "centralized":
    for _ in range(60):
        events = subprocess.check_output(["docker", "logs", sys.argv[2]], text=True).splitlines()
        if "rejected" in events:
            raise SystemExit("Invalid identity, authorization or OTLP encoding")
        if all(f"{name} /v1/{signal}" in events for name in services for signal in ("metrics", "traces")):
            break
        time.sleep(2)
    else:
        raise SystemExit("Missing authenticated trace or metric after switch")
else:
    raise SystemExit("Choose bundled or centralized")
