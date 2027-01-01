#!/usr/bin/env python3
"""Verify the release archive and four installation modes without starting a stack.

Supply --assembly for a local Release build or --version for an imported candidate.
"""
import argparse
import io
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tarfile
import tempfile


ROOT = Path(__file__).resolve().parents[1]
PROJECT = "wallowtest" + secrets.token_hex(10)
SMTP = secrets.token_hex(32)
ROUTE = secrets.token_hex(32)


def run(directory, *args, fail=False):
    env = {k: v for k, v in os.environ.items() if k in ("PATH", "HOME", "USER") or k.startswith("DOCKER_")}
    result = subprocess.run(args, cwd=directory, env=env, capture_output=True, timeout=90)
    # Never print the resolved deployment, its environment or a provider credential.
    if bool(result.returncode) != fail:
        raise RuntimeError(f"Unexpected exit {result.returncode} from {args[:2]}")
    if args[0] == "./wallow":
        for password in (SMTP, ROUTE):
            assert password.encode() not in result.stdout + result.stderr
    return result.stdout


def archive(root):
    database = root / "database"
    database.mkdir()
    (database / "PG_VERSION").write_text("18")
    old = database / ".wallow-restore"
    old.write_text("previous")
    marker = secrets.token_hex(32)
    data = run(root, "bash", "scripts/notifications/archive.sh", str(database), marker)
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as snapshot:
        assert [p for p in snapshot.getnames() if p.endswith(".wallow-restore")] == [".wallow-restore"]
        assert snapshot.extractfile(".wallow-restore").read().decode() == marker + "\n"
        assert snapshot.extractfile("./PG_VERSION").read() == b"18"
    assert old.read_text() == "previous"


def profile(managed):
    def route(key, password, sender, purpose, **extra):
        return dict(Enabled=True, Origin="https://gateway.example.org:8443", ConfigurationKey=key,
                    Tag="email", Revision="v1", Username=key, Password=password, SenderProfile=sender,
                    Purpose=purpose, Policy="Required", **extra)

    tenant = "11111111-1111-4111-8111-111111111111"
    routes = [route("inquiries", ROUTE, "inquiries", "InquirySubmitted", TenantId=tenant)]
    email = dict(EnqueueEnabled=True, DispatchEnabled=True, Routes=routes)
    if managed:
        routes.append(route("shared", secrets.token_hex(32), "default", "SharedEmail", TenantId=tenant))
        password = secrets.token_hex(32)
        platform = [route("platform", password, "identity", purpose) for purpose in (
            "MagicLinkRequested", "OtpCodeRequested", "EmailVerificationRequested", "EmailVerified",
            "PasswordResetRequested", "PasswordChanged")]
        email.update(IdentityEnabled=True, SharedEnabled=True, PlatformRoutes=platform)
    return {"ManagedEmail": email}


def validate_build(assembly, check, config, fail=False):
    if assembly is None:
        return
    # Use the same production values as the isolated image. Only the mount
    # point differs when running directly from build output.
    env = {k: v for k, v in os.environ.items() if k in ("HOME", "PATH", "DOTNET_ROOT")}
    env.update(check["environment"])
    if "Notifications__ConfigFile" in env:
        env["Notifications__ConfigFile"] = str(config)
    result = subprocess.run(["dotnet", str(assembly), "--check-notifications"],
                            cwd=assembly.parent, env=env, capture_output=True, timeout=30)
    assert bool(result.returncode) == fail, "Unexpected API validation outcome"
    if not fail:
        assert result.stdout == b"notifications: valid\n" and not result.stderr, "Invalid image sentinel"
    for secret in (SMTP, ROUTE, str(config), "gateway.example.org"):
        assert secret.encode() not in result.stdout + result.stderr, "Unsafe diagnostic"


def matrix(root, version, assembly):
    docker = root / "docker"
    env = docker / ".env.production"
    template = env.read_text()
    config = docker / "routes.json"
    cli = ("docker", "compose", "--env-file", ".env.production", "config", "--format", "json")

    def settings(**overrides):
        values = dict(COMPOSE_PROJECT_NAME=PROJECT, VERSION=version or "0.0.0", SMTP_HOST="mail.invalid",
                      SMTP_PASSWORD=SMTP, NOTIFICATIONS_SEND_PAUSED="true",
                      NOTIFICATIONS_GATEWAY_ORIGIN="https://gateway.example.org:8443")
        values.update(overrides)
        contents = template
        for key, value in values.items():
            contents, count = re.subn("^" + key + "=.*$", key + "=" + value, contents, flags=re.M)
            assert count == 1, key
        env.write_text(contents)

    for mode in ("direct", "disabled", "mixed", "managed"):
        smtp = mode in ("direct", "mixed")
        routes = mode in ("managed", "mixed")
        config.write_text(json.dumps(profile(mode == "managed")))
        # Synthetic values only, under a private temporary directory.
        config.chmod(0o444)
        selected = dict(NOTIFICATIONS_MODE=mode, NOTIFICATIONS_CONFIG_FILE="./routes.json" if routes else "")
        settings(**selected)
        output = run(docker, *cli)
        assert ROUTE.encode() not in output
        assert (SMTP.encode() in output) == smtp
        model = json.loads(output)
        api = model["services"]["wallow-api"]
        check = model["services"]["wallow-notification-check"]
        assert api["image"] == check["image"] and check["network_mode"] == "none"
        validate_build(assembly, check, config)
        assert ("notification-sender" in api["networks"]) == routes
        assert "wallow" in api["networks"]
        for name in ("wallow-notification-check", "wallow-notification-guard"):
            assert api["depends_on"][name]["condition"] == "service_completed_successfully"
        for service in model["services"].values():
            values = service.get("environment", {})
            consumer = service is api or service is check
            assert any(k.startswith("Smtp__") for k in values) == (consumer and smtp)
            assert bool(service.get("secrets")) == (consumer and routes)
            if consumer:
                assert values["Notifications__Mode"] == mode
                assert values["Notifications__SendPaused"] == "true"
                assert values["Notifications__RecoveryRequired"] == "false"
                if routes:
                    assert values["Notifications__ConfigFile"] == "/run/secrets/notifications.json"
        if not smtp:
            # The bundle must also work with every direct SMTP setting removed.
            env.write_text(re.sub(r"^SMTP_.*\n", "", env.read_text(), flags=re.M))
            without_smtp = json.loads(run(docker, *cli))
            clean = without_smtp["services"]["wallow-notification-check"]
            assert not any(k.startswith(("Smtp__", "PushSettings__")) for k in clean["environment"])
            validate_build(assembly, clean, config)
        if version or not routes:
            run(root, "./wallow", "check")
        if routes and (version or assembly):
            config.chmod(0o600)
            bad = profile(mode == "managed")
            bad["ManagedEmail"]["Routes"][0]["Origin"] = "http://gateway.example.org"
            config.write_text(json.dumps(bad))
            config.chmod(0o444)
            validate_build(assembly, check, config, fail=True)
            if version:
                run(root, "./wallow", "check", fail=True)
        config.chmod(0o600)

    for invalid in (dict(NOTIFICATIONS_MODE="typo"), dict(SMTP_PASSWORD=""), dict(SMTP_USE_SSL="false"),
                    dict(NOTIFICATIONS_MODE="managed"), dict(NOTIFICATIONS_MODE="mixed", SMTP_PASSWORD="",
                                                              NOTIFICATIONS_CONFIG_FILE="./routes.json"),
                    dict(NOTIFICATIONS_MODE="disabled", NOTIFICATIONS_CONFIG_FILE="./routes.json"),
                    dict(NOTIFICATIONS_SEND_PAUSED="typo"), dict(NOTIFICATIONS_RECOVERY_REQUIRED="true")):
        settings(**invalid)
        run(root, "./wallow", "check", fail=True)

    # An old or partially upgraded deployment must be fenceable even when its
    # configuration cannot be rendered by the new version.
    settings(NOTIFICATIONS_SEND_PAUSED="false", NOTIFICATIONS_MODE="invalid")
    run(root, "./wallow", "fence")
    for name in ("SEND_PAUSED", "RECOVERY_REQUIRED"):
        assert f"NOTIFICATIONS_{name}=true" in env.read_text().splitlines()
    run(root, "./wallow", "check", fail=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--version")
    parser.add_argument("--assembly", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        run(ROOT, "scripts/deployment-bundle.sh", str(root / "bundle.tgz"))
        run(root, "tar", "xzf", "bundle.tgz")
        assert (root / "scripts/gateway/gateway.py").is_file()
        assert (root / "scripts/gateway/check_runtime.py").is_file()
        for name in ("acceptance.md", "inventory.sql", "quarantine.sql", "flows.csv", "release.py"):
            assert (root / "scripts/notifications" / name).is_file()
        assert not list(root.rglob("*.key")) and not list(root.rglob(".env.production"))
        archive(root)
        run(root, "./wallow", "init", "demo.example.org")
        matrix(root, args.version, args.assembly.resolve() if args.assembly else None)
    print("Verified four Compose modes, launcher rejections, fencing and physical restore marker.")
    if args.version:
        print("Verified the locally imported API image with valid and invalid profiles.")
    if args.assembly:
        print("Verified API preflight output and rejection of unsafe profiles against the compiled assembly.")
