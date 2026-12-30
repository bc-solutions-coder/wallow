#!/usr/bin/env python3
"""Check the saved dashboard queries with promtool and a disposable Loki.

Run from any directory with Python 3 and Docker. No existing data or credentials
are needed. Only the temporary container receives synthetic records.
"""
import json
from pathlib import Path
import subprocess
import time
import urllib.error
import urllib.parse
import urllib.request

HERE = Path(__file__).resolve().parent
BUNDLED = HERE.parent / "grafana" / "dashboards"
IMAGE = "grafana/otel-lgtm:0.44.0"
COUNT = "http_server_request_duration_seconds_count"


def docker(*args, data=None):
    return subprocess.check_output(["docker", *args], text=True, input=data).strip()


def expressions(path, variables):
    dashboard = json.loads(path.read_text())
    defaults = {item["name"]: item["allValue"] for item in dashboard["templating"]["list"]
                if item.get("includeAll")}
    values = {**defaults, "__rate_interval": "5m", "__interval": "5m", **variables}
    for panel in dashboard["panels"]:
        for target in panel.get("targets", []):
            expr = target["expr"]
            for name, value in values.items():
                expr = expr.replace("$" + name, value)
            yield panel["id"], target, expr


def metrics(container):
    # Six hours of one-minute samples. The two latency distributions have
    # different cumulative bucket counts for exactly the same request volume.
    cases = []
    for name, successes, client, server in [
        ("fast success and slow failure", 1, 0, 1),
        ("healthy with no error series", 100, 0, 0),
        ("client errors only", 3, 1, 0),
        ("idle", 0, 0, 0),
        ("missing", None, 0, 0),
    ]:
        inputs = []
        checks = []

        def series(metric, labels, increment):
            inputs.append({"series": metric + "{" + labels + "}", "values": f"0+{increment}x360"})

        labels = 'job="api",instance="a",service_name="api",service_namespace="alpha",deployment_environment_name="test",service_version="r1"'
        if successes is not None:
            series("target_info", labels, 0)
            for code, delta in [(200, successes), (400, client), (500, server)]:
                if not delta and code != 200:
                    continue
                status = labels + f',http_response_status_code="{code}"'
                series(COUNT, status, delta)
                series(COUNT.replace("_count", "_bucket"), status + ',le="0.1"', delta if code == 200 else 0)
                series(COUNT.replace("_count", "_bucket"), status + ',le="+Inf"', delta)
        for job, env in [("web", "test"), ("api", "other")]:
            series(COUNT, f'job="{job}",instance="b",deployment_environment_name="{env}",'
                          'service_version="r2",http_response_status_code="500"', 1000)

        total = (successes or 0) + client + server
        def expect(expr, value):
            samples = [] if value is None else [{"labels": "{}", "value": value}]
            checks.append({"expr": expr, "eval_time": "6h", "exp_samples": samples})

        for panel, target, expr in expressions(BUNDLED / "aspnetcore-otel.json", {"job": "api", "instance": "a"}):
            if panel == 47:
                failures = {"4XX": client, "5XX": server, "All": client + server}[target["refId"]]
                expect(expr, failures / total if total else None)
        for panel, _, expr in expressions(BUNDLED / "slo-monitoring.json", {"job": "api", "environment": "test"}):
            if panel in (1, 7):
                expect(expr, 100 * (1 - server / total) if total else None)
            elif panel == 8:
                expect(expr, (server / total) / (1 - 0.999) if total else None)
            elif panel == 11:
                expect(expr, int(total > 0) if successes is not None else None)
        selection = {"application": "alpha", "service": "api", "release": "r1", "environment": "test"}
        for panel, target, expr in expressions(HERE / "dashboards/applications.json", selection):
            if panel == 8:
                expect(f"sum({expr})", total / 60 if successes is not None else None)
            elif panel == 9:
                expect(f"sum({expr})", server / total if total else None)
            elif panel == 3 and total:
                # A single selected service and three percentiles, even when every request succeeds.
                expect(f"count({expr})", 1)
        assert len(checks) == (13 if total else 10), "Missing a dashboard target"
        cases.append({"name": name, "interval": "1m", "input_series": inputs, "promql_expr_test": checks})

    spec = {"rule_files": [], "fuzzy_compare": True, "tests": cases}
    print(docker("exec", "-i", container, "/otel-lgtm/prometheus/promtool", "test", "rules", "/dev/stdin",
                 data=json.dumps(spec)))
    print("Prometheus verified 59 panel values and empty results")


def logs(port):
    base = f"http://127.0.0.1:{port}"
    for _ in range(90):
        try:
            with urllib.request.urlopen(base + "/ready", timeout=3):
                break
        except (urllib.error.URLError, TimeoutError):
            time.sleep(1)
    else:
        raise TimeoutError("Disposable Loki did not become ready")

    now = time.time_ns()
    line = 'event_name=faro.performance.resource event_data_duration=10 type=web-vitals value_lcp=20'
    streams = []
    for app, service, release, level in [("alpha", "api", "r1", "ERROR"), ("beta", "worker", "r2", "INFO")]:
        streams.append({"stream": {"service_namespace": app, "deployment_environment_name": "test",
                                   "service_version": release, "severity_text": level, "service_name": service},
                        "values": [[str(now), service]]})
    for app, release in [("alpha", "r1"), ("browser-only", "r2")]:
        streams.append({"stream": {"app_namespace": app, "app_environment": "test", "app_version": release},
                        "values": [[str(now), line]]})
    request = urllib.request.Request(base + "/loki/api/v1/push", json.dumps({"streams": streams}).encode(),
                                     {"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=10) as response:
        assert response.status == 204

    for variables, servers, browsers in [
        ({}, {"api", "worker"}, {"alpha", "browser-only"}),
        ({"application": "alpha"}, {"api"}, {"alpha"}),
        ({"application": "(alpha|beta)"}, {"api", "worker"}, {"alpha"}),
        ({"application": "browser-only"}, set(), {"browser-only"}),
        ({"service": "worker", "severity": "INFO", "release": "r2"}, {"worker"}, {"browser-only"}),
    ]:
        results = {}
        for panel, target, expr in expressions(HERE / "dashboards/applications.json", variables):
            if target["datasource"]["type"] == "prometheus":
                continue
            query = urllib.parse.urlencode({"query": expr, "start": now - 60_000_000_000,
                                            "end": now + 1_000_000_000, "step": "5"})
            with urllib.request.urlopen(base + "/loki/api/v1/query_range?" + query, timeout=15) as response:
                results[panel] = json.load(response)["data"]["result"]
        assert len(results) == 6
        assert {s["stream"]["service_name"] for s in results[5]} == servers, variables
        assert {s["stream"]["app_namespace"] for s in results[6]} == browsers, variables
        if not variables:
            assert {s["metric"]["service_name"] for s in results[1]} == servers
            assert {s["metric"]["service_name"] for s in results[2]} == {"api"}
            for panel, value in [(4, 10), (7, 20)]:
                assert {float(s["values"][-1][1]) for s in results[panel]} == {value}
    print("Loki verified all six targets across five selections")


def main():
    container = docker("run", "-d", "--rm", "-p", "127.0.0.1::3100", IMAGE)
    try:
        metrics(container)
        logs(docker("port", container, "3100/tcp").split(":")[-1])
    finally:
        docker("rm", "-f", container)


if __name__ == "__main__":
    main()
