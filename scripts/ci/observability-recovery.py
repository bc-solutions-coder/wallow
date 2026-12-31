#!/usr/bin/env python3
"""Rehearse private ingestion, outage and cold restoration on an isolated, disposable project."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile
import time

from observability_evidence import burst, sustained

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "docker/observability"
PROJECT = "wallowrecovery" + secrets.token_hex(6)
PYTHON = "python:3.13-alpine@sha256:2dafa4c95926379dcc636436837cce19e084c7c42cf65f141e011529febca06e"
SERVICES = ["garage", "loki", "tempo", "prometheus", "grafana", "alloy", "gateway"]


def check_reading(output, stopped=None):
    """Require a read failure for the stopped store and fresh data in the other stores."""
    reading = json.loads(output)
    signals = {"loki": "logs", "tempo": "traces", "prometheus": "metrics"}
    if set(reading) != set(signals.values()):
        raise RuntimeError("Incomplete freshness probe")
    for service, signal in signals.items():
        value = reading[signal]
        if service == stopped:
            if value != "read":
                raise RuntimeError("Expected a missing " + signal + " read")
        elif type(value) not in (int, float) or not 0 <= value <= 60:
            raise RuntimeError("Expected a fresh " + signal + " read")
    print(json.dumps(reading), flush=True)


def exercise(work, args, report):
    # Only generated secrets, service-owned scratch storage and this project are ever touched.
    project = work / "project"
    storage = work / "storage"
    project.mkdir()
    storage.mkdir()
    for pattern in ("*.yml", "*.toml", "*.alloy", "verify-*.py", "setup.py", "dashboards/*.json"):
        for source in SOURCE.glob(pattern):
            target = project / source.relative_to(SOURCE)
            target.parent.mkdir(exist_ok=True)
            shutil.copyfile(source, target)
            target.chmod(0o644)
    (project / "dashboards").chmod(0o755)
    config = project / "compose.yml"
    config.write_text(config.read_text().replace("context: ../..", f"context: {json.dumps(str(ROOT))}"))
    envfile = project / ".env"
    envfile.write_text(f"OBSERVABILITY_DATA_DIR={storage}/live\nGARAGE_RPC_SECRET={secrets.token_hex(32)}\n")
    envfile.chmod(0o600)
    env = {k: v for k, v in os.environ.items() if k in ("PATH", "HOME", "USER") or k.startswith("DOCKER_")}
    compose = ["docker", "compose", "--project-name", PROJECT, "--env-file", ".env", "-f", "compose.yml",
               "--profile", "query", "--profile", "ingestion"]
    setup = ["python3", "setup.py", "--project", PROJECT]

    def run(*args, script=None):
        return subprocess.run(args, input=script, cwd=project, env=env, text=True, check=True,
                              stdout=subprocess.PIPE, timeout=900).stdout.strip()

    def consumers():
        # Pass only the scratch project's network, credentials and the local package.
        # Query sizes through a helper because the stores own private directories.
        def size():
            return int(files("import subprocess; print(int(subprocess.check_output(['du','-sk','live']).split()[0])*1024)"))

        candidate = Path(os.environ["CI_PACKAGE_DIR"]).resolve(strict=True)
        if not (candidate / "telemetry.tgz").is_file():
            raise RuntimeError("Pack the telemetry candidate before starting a workload")
        report["package_sha256"] = hashlib.sha256((candidate / "telemetry.tgz").read_bytes()).hexdigest()
        runtime = {key: value for key, value in os.environ.items()
                   if key in ("DOTNET_ROOT", "NUGET_PACKAGES", "PLAYWRIGHT_BROWSERS_PATH")}
        runtime.update(env, CI_PACKAGE_DIR=str(candidate), OBSERVABILITY_PROOF_PROJECT=PROJECT,
                       OBSERVABILITY_PROOF_NETWORK=PROJECT + "_storage", OBSERVABILITY_PROOF_DIR=str(project),
                       PROOF_STRESS="1",
                       PROOF_RATE=str(args.rate), PROOF_SECONDS=str(args.seconds),
                       PROOF_SUCCESS="0" if args.scenario == "failure" else "1",
                       PROOF_REPLICAS="2" if args.scenario == "replicas" else "1",
                       PROOF_BROWSER="1" if args.scenario == "browser" else "0",
                       PROOF_DISABLED="1" if args.scenario == "disabled" else "0")

        def consumer(script):
            result = subprocess.run([ROOT / "scripts" / script], cwd=ROOT, env=runtime, timeout=1200,
                                    stdout=subprocess.PIPE, text=True)
            if result.returncode:
                # Sustained tests write their measurements before checking for loss.
                for line in reversed(result.stdout.splitlines()):
                    if line.startswith('{"requests":'):
                        report["load"] = sustained(json.loads(line), PROJECT)
                        break
                result.check_returncode()
            return json.loads(result.stdout.strip().splitlines()[-1])

        server = consumer("check-telemetry-consumer.sh")
        if not server.get("correlated") or not server.get("sanitized"):
            raise RuntimeError("External server signal verification failed")
        report["server_verified"] = True
        initial_size = size()
        measurements = consumer("check-browser-telemetry-consumer.sh")
        measurements["diskGrowthBytes"] = size() - initial_size
        report["load"] = sustained(measurements, PROJECT)
        report["browser_verified"] = args.scenario != "disabled"

    def files(code):
        return run("docker", "run", "--rm", "--network", "none", "-v", f"{storage}:/scratch",
                   "-w", "/scratch", PYTHON, "python", "-c", code)

    def registry(action):
        return run("docker", "run", "--rm", "-i", "--network", PROJECT + "_storage", "-e", "NO_PROXY=*", "-e", "no_proxy=*",
                   "--env-file", "gateway.local", "--env-file", "restore.local", PYTHON,
                   "python", "-", action, script=(SOURCE / "verify-registry.py").read_text())

    def probe(name, *args, private=None):
        flags = ["--env-file", private] if private else []
        return run("docker", "run", "--rm", "-i", "--network", PROJECT + "_storage", "-e", "NO_PROXY=*", "-e", "no_proxy=*", *flags, PYTHON,
                   "python", "-", *args, script=(SOURCE / name).read_text())

    def ready():
        # Loki 3.7.7 can pass /ready while its WAL refuses writes at 90% usage.
        # The Docker writable layers may share a filesystem with this project.
        capacity = shutil.disk_usage(storage)
        if capacity.used / capacity.total >= 0.90:
            raise RuntimeError("Loki WAL filesystem at or above 90% usage. "
                               "Set TMPDIR to a private Docker-accessible filesystem with more space.")
        probe("verify.py", "ready")

    def canary(stopped=None, recovering=False):
        try:
            reading = run(*compose, "run", "--rm", "--no-deps", "-T", "freshness", "--once")
        except subprocess.CalledProcessError as failure:
            if failure.returncode != 1 or not failure.stdout:
                raise
            reading = failure.stdout
            if recovering:
                outcome = json.loads(reading)
                missing = [key for key in ("logs", "traces", "metrics")
                           if outcome.get(key) in ("read", "write", "partial")]
                if not missing:
                    raise
                print(json.dumps({"unrecovered": missing}), flush=True)
                return False
        check_reading(reading, stopped)
        return True

    def await_recovery():
        # Store readiness precedes a successful end-to-end export. Record every
        # failed probe. Each attempt writes a new marker, never a replay.
        for attempt in range(1, 4):
            if canary(recovering=True):
                return attempt
        raise RuntimeError("Signal recovery failed after three new probes")

    try:
        files("""import os
for name, uid in dict(garage=0,loki=10001,tempo=10001,prometheus=65534,grafana=472,alloy=0,gateway=1654).items():
    os.makedirs('live/'+name)
    os.chown('live/'+name, uid, uid)
""")
        run(*setup)
        run(*compose, "up", "-d", "--build", "--wait", *SERVICES)
        ready()
        run(*setup, "--provision-freshness")
        canary()
        report["initial_probe"] = True
        if args.scenario != "recovery":
            consumers()
            canary()
            report["final_probe"] = True
            return
        credentials = project / "restore.local"
        credentials.write_text(f"RESTORE_FIXTURE={secrets.token_hex(16)}\nRESTORE_OLD={secrets.token_hex(32)}\n"
                               f"RESTORE_NEW={secrets.token_hex(32)}\n")
        credentials.chmod(0o600)
        acknowledgements = registry("seed")
        evidence = probe("verify.py", "seed")
        report["burst"] = burst(json.loads(probe("verify-load.py", private="gateway.local")))
        print(json.dumps(report["burst"]), flush=True)
        probe("verify-collector-boundaries.py", private="collector.local")
        for service in ("alloy", "loki", "tempo", "prometheus"):
            run(*compose, "stop", service)
            if service == "alloy":
                print(probe("verify-load.py", "--outage", private="gateway.local"), flush=True)
            else:
                canary(stopped=service)
            started = time.monotonic()
            run(*compose, "start", service)
            ready()
            attempts = await_recovery()
            measurement = dict(probes=attempts, recovered_seconds=round(time.monotonic()-started, 2))
            report.setdefault("recovery", {})[service] = measurement
            print(json.dumps({"service": service, **measurement}), flush=True)
        # Quiesce every writer, copy as numeric owners and swap only these disposable directories.
        run(*compose, "stop", *SERVICES)
        started = time.monotonic()
        files("import os,subprocess; os.rename('live','offline'); subprocess.run(['cp','-a','offline','live'],check=True)")
        # Release the stopped containers before recreation so the test only needs
        # one set of writable layers. All data is in this project's bind mounts.
        run(*compose, "rm", "-f", *SERVICES)
        run(*compose, "up", "-d", "--wait", *SERVICES)
        ready()
        assert registry("verify") == acknowledgements, "Registration or rotation deadline changed after restore"
        print(probe("verify.py", "query", "--evidence", evidence))
        # Reuse the exact old bearer without re-provisioning.
        canary()
        report.update(restored_seconds=round(time.monotonic()-started, 2), registration_survived=True)
        print(json.dumps(report))
    finally:
        run(*compose, "down", "--timeout", "20")
        files("import shutil; shutil.rmtree('live',ignore_errors=True); shutil.rmtree('offline',ignore_errors=True)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scenario", choices=("recovery", "browser", "replicas", "failure", "disabled"),
                        default="recovery")
    parser.add_argument("--rate", type=int, choices=(1, 5, 10, 50), default=5)
    parser.add_argument("--seconds", type=int, default=300)
    parser.add_argument("--summary", type=Path)
    options = parser.parse_args()
    if not 1 <= options.seconds <= 300:
        parser.error("Run for 1 to 300 seconds")
    summary = dict(scenario=options.scenario, passed=False)
    try:
        with tempfile.TemporaryDirectory(prefix=PROJECT) as directory:
            exercise(Path(directory), options, summary)
        summary["passed"] = True
    finally:
        if options.summary:
            with options.summary.open("x") as output:
                json.dump(summary, output, indent=2, allow_nan=False)
