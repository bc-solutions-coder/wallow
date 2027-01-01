#!/usr/bin/env python3
"""Run one isolated Wallow guest status change. Offline unless explicitly armed."""
import argparse
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import signal
import stat
import subprocess
import sys
import tempfile
import uuid

ROOT = Path(__file__).resolve().parents[1]
DOCKER = ROOT / "docker"
PROJECT = ROOT / "api/tests/Wallow.Api.Tests"
OUTPUT = PROJECT / "bin/Release/net11.0"
API = ROOT / "api/src/Wallow.Api"
DEFAULT = DOCKER / "notification-secrets/zeptomail.json"
EXAMPLE = DOCKER / "zeptomail.secrets.example.json"
HOST = "gateway.example.test"
FIELDS = {"agent", "smtp_host", "smtp_password", "sender", "recipient"}
MAILBOX = r"[A-Za-z0-9_+%-]+(?:\.[A-Za-z0-9_+%-]+)*@(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}"


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "Duplicate configuration key.")
    return result


def outside_api_mounts(path):
    require(not any(path.is_relative_to(root.resolve()) for root in (OUTPUT, API)),
            "Keep private files outside API source and build output.")


def private_path(path):
    # Resolve directory aliases before checking both the checkout and its ignored exception.
    path = path.parent.resolve() / path.name
    require(not path.is_relative_to(ROOT) or path.parent.is_relative_to(ROOT / "docker/notification-secrets"),
            "Keep secrets outside the checkout or under docker/notification-secrets.")
    outside_api_mounts(path)
    return path


def initialize(path):
    path = private_path(path)
    path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    with os.fdopen(os.open(path, os.O_CREAT | os.O_WRONLY | os.O_EXCL, 0o600), "wb") as output:
        output.write(EXAMPLE.read_bytes())


def read_config(path):
    path = private_path(path)
    require(not path.is_symlink(), "Use a private file, never a symlink.")
    try:
        handle = os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK)
    except OSError:
        raise ValueError("Cannot open private settings. Check the path and permissions or run init.") from None
    with os.fdopen(handle, "rb") as source:
        info = os.fstat(source.fileno())
        require(stat.S_ISREG(info.st_mode) and info.st_nlink == 1 and info.st_size <= 16384,
                "Use init to create a regular, private JSON file.")
        require(not info.st_mode & 0o077, "Restrict the secrets file to its owner (chmod 600).")
        data = json.loads(source.read(16385), object_pairs_hook=unique)
    require(isinstance(data, dict) and set(data) == FIELDS and all(isinstance(v, str) for v in data.values()),
            "Use exactly the five text fields from the example.")
    require(data["agent"] in ("sandbox", "live"), "Select sandbox or live.")
    require(re.fullmatch(r"smtp\.zeptomail\.(?:com|eu|in|com\.au|ca|jp|com\.cn|uk)", data["smtp_host"]),
            "Use the exact ZeptoMail SMTP hostname from your Agent. Only approved regional names are supported.")
    require(re.fullmatch(r"[!-~]{1,2048}", data["smtp_password"]), "Supply the Agent SMTP password.")
    for key in ("sender", "recipient"):
        value = data[key]
        require(len(value) <= 254 and value.find("@") <= 64 and re.fullmatch(MAILBOX, value),
                f"Set {key} to one bare mailbox with a lowercase domain.")
    require(data["sender"].lower() != data["recipient"].lower(), "Use separate sender and recipient mailboxes.")
    return data


def selection(args):
    if args.action == "offline":
        require(not args.confirm_send and args.secrets == DEFAULT, "Offline mode does not use credentials.")
        return dict(agent="offline", smtp_host="sink.example.test", smtp_password=secrets.token_hex(32),
                    sender="notifications@example.org", recipient="guest+pilot@example.net")
    config = read_config(args.secrets)
    if args.action != "check":
        require(args.action == config["agent"] and args.confirm_send,
                "Specify the matching agent and --confirm-send to authorize one external submission.")
    return config


def write(path, value):
    path.write_text(value, encoding="utf-8")
    # Private 0700 parent. Allow read-only file mounts under mapped container UIDs.
    path.chmod(0o444)


def certificate(work, name):
    subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                    "-subj", f"/CN={name}.example.test", "-addext", f"subjectAltName=DNS:{name}.example.test",
                    "-keyout", work / (name + ".key"), "-out", work / (name + ".crt")],
                   check=True, stderr=subprocess.DEVNULL)
    for suffix in (".key", ".crt"):
        (work / (name + suffix)).chmod(0o444)


def stage(work, config):
    # No directory containing provider credentials enters a build context or Wallow.
    require(not work.resolve().is_relative_to(ROOT), "Use a temporary directory outside the checkout (set TMPDIR).")
    outside_api_mounts(work.resolve())
    (work / "docker").mkdir()
    (work / "state").mkdir()
    (work / "state").chmod(0o733)  # relay-only mount inside the private parent, writable by mapped UIDs
    (work / "scripts/gateway").mkdir(parents=True)
    (work / "fixture").mkdir()
    (work / "proof").mkdir()
    (work / "proof").chmod(0o755)  # relay reads only the synthetic inquiry ID
    for name in ("docker-compose.test", "docker-compose.apprise", "docker-compose.notification-journey",
                 "docker-compose.notification-gateway", "docker-compose.zeptomail", "compose.zeptomail-online"):
        shutil.copyfile(DOCKER / (name + ".yml"), work / "docker" / (name + ".yml"))
    for name in ("gateway/gateway.py", "gateway/gunicorn.conf.py", "provision_apprise_push.py"):
        write(work / "scripts" / name, (ROOT / "scripts" / name).read_text(encoding="utf-8"))
    for name in ("gateway", "relay", "sink"):
        certificate(work, name)
    shutil.copyfile(work / "gateway.crt", work / "fixture/gateway.crt")
    gateway_secret = secrets.token_hex(32)
    relay_secret = secrets.token_hex(32)
    write(work / "fixture/sender", gateway_secret)
    write(work / "fixture/recipient", config["recipient"])
    if config["agent"] == "offline":
        write(work / "sink.auth", "emailapikey:" + config["smtp_password"] + "\n")
    write(work / "relay.json", json.dumps(dict(config, relay_password=relay_secret)))
    write(work / "routes.json", json.dumps([dict(
        ConfigurationKey="wallowtest", Username="wallow", Password=gateway_secret, Tag="email",
        Destinations=[config["recipient"]], From=config["sender"], SmtpHost="relay.example.test",
        ProviderUser="pilot", ProviderPassword=relay_secret, AllowAttachment=False)]))


def check_isolation(model, offline, work):
    require(model.get("name") == work.name, "Unexpected Compose project.")
    for group in ("networks", "volumes"):
        for name, resource in model[group].items():
            require(not resource.get("external") and resource.get("name") == f"{work.name}_{name}"
                    and not resource.get("driver_opts"), "Expected disposable project resources.")
    networks = dict.fromkeys(("sender", "delivery", "wallow-test"), True)
    networks["provider"] = offline
    require({k: bool(v.get("internal")) for k, v in model["networks"].items()} == networks,
            "Unexpected network boundary.")
    peers = {"journey": {"sender", "wallow-test"}, "relay": {"delivery", "provider"},
             "notification-gateway": {"sender", "delivery"}, "postgres": {"wallow-test"},
             "valkey": {"wallow-test"}, "mailpit": {"wallow-test"}}
    if offline:
        peers["sink"] = {"provider"}
    require(set(model["services"]) == set(peers), "Unexpected service.")
    require(model["services"]["relay"]["image"] == "wallow-zepto-relay:" + work.name, "Unexpected relay image.")
    # The API source and binaries are mounted separately by the test command.
    permitted = {
        "journey": {"fixture", "proof"},
        "relay": {"relay.json", "relay.crt", "relay.key", "sink.crt", "state", "proof"},
        "notification-gateway": {"scripts/gateway/gateway.py", "scripts/gateway/gunicorn.conf.py",
                                 "scripts/provision_apprise_push.py", "gateway.key", "gateway.crt",
                                 "routes.json", "relay.crt"},
        "sink": {"sink.key", "sink.crt", "sink.auth"},
    }
    for name, service in model["services"].items():
        mounts = [v for v in service.get("volumes", []) if v["type"] == "bind"]
        require({Path(v["source"]).resolve() for v in mounts} == {work / p for p in permitted.get(name, ())}
                and all(v.get("read_only") or (name, v["target"], v["source"]) in {
                    ("journey", "/proof", str(work / "proof")), ("relay", "/state", str(work / "state"))}
                        for v in mounts) and not service.get("volumes_from"), "Unexpected pilot mount.")
        require(set(service["networks"]) == peers[name] and not service.get("ports")
                and not service.get("privileged") and not service.get("network_mode"),
                "Unexpected network membership or exposed port.")


def marker(path):
    # Container output is untrusted. Never echo arbitrary file contents.
    try:
        with os.fdopen(os.open(path, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK), "rb") as source:
            if stat.S_ISREG(os.fstat(source.fileno()).st_mode):
                return source.read(37).decode("ascii")
    except (OSError, UnicodeError):
        pass
    return ""


def inquiry_id(work):
    value = marker(work / "proof/inquiry")
    try:
        if str(uuid.UUID(value)) == value:
            return value
    except ValueError:
        pass
    return None


FAILURES = {
    "mismatch": "The relay refused the envelope or content.",
    "authentication": "SMTP login refused. Check the Agent, region, SMTP password and IP restrictions.",
    "tls": "TLS failed. Check the server hostname, trusted CAs and port 465.",
    "connection": "Connection failed. Check DNS, regional hostname and outbound TCP 465.",
    "rejected": "SMTP rejected the message. Check the verified sender, recipient and Agent logs.",
}


def report_incomplete(work, offline):
    result = marker(work / "state/result")
    outcome = "SMTP accepted" if result == "accepted" else FAILURES.get(result, "SMTP outcome unknown")
    print(f"Incomplete journey. Inquiry {inquiry_id(work) or 'ID unavailable'}. {outcome}", file=sys.stderr)
    if offline:
        print("Only the offline sink was used.", file=sys.stderr)
    else:
        print("Check the Agent log and mailbox before any new external submission.", file=sys.stderr)


def compose_for(work, offline):
    env = {k: v for k, v in os.environ.items() if not k.startswith("COMPOSE_")}
    env.update(GATEWAY_HOST=HOST, GATEWAY_CERT_FILE=str(work / "gateway.crt"),
               GATEWAY_KEY_FILE=str(work / "gateway.key"), GATEWAY_ROUTES_FILE=str(work / "routes.json"),
               APPRISE_TEST_ADMIN_PASSWORD=secrets.token_hex(32), APPRISE_TEST_DB_PASSWORD=secrets.token_hex(32))
    base = ["docker", "compose", "--env-file", os.devnull, "-p", work.name, "--profile", "journey",
            "-f", "docker/docker-compose.zeptomail.yml"]
    base += ["--profile", "offline"] if offline else ["-f", "docker/compose.zeptomail-online.yml"]

    def compose(*args, check=True):
        return subprocess.run([*base, *args], cwd=work, env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                              check=check, timeout=300)

    return compose


def run_journey(work, compose, offline):
    runner = work.name + "-journey-run"
    test = None
    try:
        print("Running one synthetic guest status change.", flush=True)
        test = compose("run", "--rm", "--name", runner, "--no-deps", "-T", "-v", f"{OUTPUT}:/tests:ro",
                       "-v", f"{API}:{API}:ro", "journey", "dotnet", "vstest", "/tests/Wallow.Api.Tests.dll",
                       "--TestCaseFilter:Fixture=ZeptoMail", "--", "RunConfiguration.TreatNoTestsAsError=true",
                       check=False)
        inquiry = inquiry_id(work)
        if test.returncode or not inquiry or marker(work / "proof/verified") != inquiry:
            if offline:
                sys.stderr.buffer.write((test.stdout + test.stderr)[-6800:])
            raise ValueError("Wallow delivery checks failed.")
        compose("exec", "-T", "relay", "python", "-B", "/relay.py", "verify")
    except (Exception, KeyboardInterrupt):
        report_incomplete(work, offline)
        if test is None:
            # A timed-out Compose client can leave the one-off container running.
            try:
                subprocess.run(["docker", "rm", "-f", runner], capture_output=True, timeout=30)
            except (OSError, subprocess.SubprocessError):
                print(f"Check for remaining container {runner}.", file=sys.stderr)
        raise
    return inquiry


def run(work, config):
    offline = config["agent"] == "offline"
    project = work.name
    image = "wallow-zepto-relay:" + project
    compose = compose_for(work, offline)
    check_isolation(json.loads(compose("config", "--format", "json").stdout), offline, work)
    print(f"Checked networks for {project}. Building the one-shot relay.", flush=True)
    build = ["docker", "build", "-t", image]
    if os.environ.get("PIP_CERT"):
        build += ["--secret", "id=pip_ca,src=" + os.environ["PIP_CERT"]]
    verified = built = False
    try:
        subprocess.run([*build, DOCKER / "zeptomail-relay"], check=True, stdout=subprocess.DEVNULL)
        built = True
        services = ["postgres", "valkey", "mailpit", "notification-gateway", "relay"]
        print("Starting private Wallow dependencies and TLS gateway.", flush=True)
        startup = compose("up", "-d", "--wait", "--wait-timeout", "120", *services,
                          *(["sink"] if offline else []), check=False)
        if startup.returncode:
            if offline:
                sys.stderr.buffer.write(startup.stderr[-1600:])
            raise ValueError("One or more disposable services failed to start.")
        inquiry = run_journey(work, compose, offline)
        verified = True
        print(f"Verified one queued operation and SMTP acceptance for inquiry {inquiry}.")
        if offline:
            print("Exactly one matching Mailpit receipt. No ZeptoMail credentials or external SMTP used.")
        else:
            print("Check the Agent log and, for live delivery, the independent inbox. Do not resend on uncertainty.")
    finally:
        # Always attempt both cleanup steps without replacing the original failure.
        cleanup_failed = False
        try:
            if built:
                compose("down", "--volumes", "--timeout", "5", "--remove-orphans")
        except (OSError, subprocess.SubprocessError):
            cleanup_failed = True
        try:
            removed = subprocess.run(["docker", "image", "rm", image], capture_output=True, timeout=30)
            cleanup_failed |= built and removed.returncode != 0
        except (OSError, subprocess.SubprocessError):
            cleanup_failed = True
        if cleanup_failed:
            print(f"Check remaining Docker resources for {project}. Do not resend for cleanup.", file=sys.stderr)
            if verified:
                raise ValueError("Delivery verified but cleanup incomplete.")


def main():
    parser = argparse.ArgumentParser(description=__doc__, allow_abbrev=False)
    parser.add_argument("action", nargs="?", default="offline", choices=("init", "check", "offline", "sandbox", "live"))
    parser.add_argument("--confirm-send", action="store_true", help="authorize one submission using the selected Agent")
    parser.add_argument("--no-build", action="store_true", help="reuse a current Release API test build")
    parser.add_argument("--secrets", type=Path, default=DEFAULT, help="private JSON file for init, check or a provider trial")
    args = parser.parse_args()
    if args.action == "init":
        initialize(args.secrets)
        print("Created a private template. Fill the selected file locally, then run check.")
        if args.secrets == DEFAULT:
            print("docker/notification-secrets/zeptomail.json")
        return
    config = selection(args)
    if args.action == "check":
        print("Local settings validated. Agent type, credentials and provider access still require verification.")
        return
    if not args.no_build:
        subprocess.run(["dotnet", "build", str(PROJECT), "--configuration", "Release"], cwd=ROOT / "api", check=True)
    require((OUTPUT / "Wallow.Api.Tests.dll").is_file(), "Build the API tests first.")
    print(f"Selected {config['agent']} trial.", flush=True)
    with tempfile.TemporaryDirectory(prefix=f"wallow-zepto-{secrets.token_hex(6)}-") as directory:
        work = Path(directory).resolve()
        print(f"Private directory and Docker project: {work.name}", flush=True)
        stage(work, config)
        run(work, config)


if __name__ == "__main__":
    os.umask(0o077)
    signal.signal(signal.SIGTERM, signal.default_int_handler)
    try:
        main()
    except FileExistsError:
        raise SystemExit("File already exists. The pilot never overwrites a secrets file.") from None
    except (json.JSONDecodeError, UnicodeError, RecursionError):
        raise SystemExit("Invalid JSON or encoding. Check the local file without sharing its contents.") from None
    except ValueError as error:
        raise SystemExit(str(error)) from None
    except (OSError, subprocess.SubprocessError, KeyboardInterrupt):
        raise SystemExit("Pilot interrupted or command failed. Verify Docker, SDK, OpenSSL and cleanup. Check any external attempt before retrying.") from None
