"""Read-only checks against the operator's running Docker project. Never print inspect data."""
import argparse
import json
from pathlib import Path
import re
import subprocess


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def inspect(kind, name):
    require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]*", name), "invalid resource name")
    output = subprocess.run(["docker", kind, "inspect", name], check=True,
                            stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=15)
    record, = json.loads(output.stdout)
    return record


def check_container(container, image, keys, custom_ca, hostname):
    config, host = container["Config"], container["HostConfig"]
    require(container["State"]["Running"] and container["State"]["Health"]["Status"] == "healthy",
            "gateway unhealthy")
    require(config["Image"] == image and not config["Entrypoint"] and
            config["Cmd"] == ["gunicorn", "--config", "/gateway/gunicorn.conf.py", "gateway:create_gateway()"],
            "unexpected gateway image or entry point")
    require(config["User"] == "65532:65532" and host["ReadonlyRootfs"] and not host["Privileged"]
            and not host["Devices"] and not host["CapAdd"] and "ALL" in (host["CapDrop"] or [])
            and any(opt in ("no-new-privileges", "no-new-privileges:true") for opt in host["SecurityOpt"] or [])
            and not host["PublishAllPorts"] and not host["PortBindings"] and not host["ExtraHosts"]
            and all(not binding for binding in container["NetworkSettings"]["Ports"].values()),
            "unexpected privileges, port or host alias")
    env = dict(pair.split("=", 1) for pair in config["Env"])
    require(config["WorkingDir"] == "/opt/apprise/webapp" and env.get("PYTHONPATH") == "/gateway"
            and not env.get("GUNICORN_CMD_ARGS") and env.get("GATEWAY_HOST") == hostname,
            "unexpected Python or host configuration")
    expected = {"APPRISE_AUTH_REQUIRED": "yes", "APPRISE_ALLOW_TEMPLATES": "yes", "APPRISE_STATELESS_MODE": "disabled",
                "APPRISE_CONFIG_LOCK": "yes", "APPRISE_WEBHOOK_URL": "", "APPRISE_REJECT_URLS": "*",
                "APPRISE_ALLOW_URLS": "", "APPRISE_ALLOW_PATHS": "/run/firebase", "APPRISE_STORAGE_MODE": "memory"}
    require(all(env.get(key) == value for key, value in expected.items()), "unsafe Apprise settings")
    files = {"/gateway/gateway.py", "/gateway/gunicorn.conf.py", "/gateway/provision_apprise_push.py",
             "/run/tls.crt", "/run/tls.key", "/run/routes.json"}
    for key in keys:
        require(re.fullmatch(r"wp[0-9a-f]{40}", key), "invalid Firebase enrollment")
        files.add("/run/firebase/" + key + ".json")
    if custom_ca:
        require(re.fullmatch(r"/run/[A-Za-z0-9_-]+[.]crt", custom_ca) and custom_ca not in files
                and env.get("SSL_CERT_FILE") == custom_ca, "unexpected CA")
        files.add(custom_ca)
    else:
        require(not env.get("SSL_CERT_FILE"), "unapproved CA")
    scratch = {"/tmp", "/attach", "/config", "/plugin"}
    require(set(host["Tmpfs"]) == scratch and all({"noexec", "nosuid", "nodev"} <= set(opts.split(","))
            for opts in host["Tmpfs"].values()), "temporary storage changed")
    require(all(m["Destination"] in scratch for m in container["Mounts"] if m["Type"] == "tmpfs"),
            "unexpected temporary mount")
    mounts = [mount for mount in container["Mounts"] if mount["Type"] != "tmpfs"]
    require({m["Destination"] for m in mounts} == files and len(mounts) == len(files)
            and all(m["Type"] == "bind" and not m["RW"] for m in mounts), "unapproved or writable mount")

    # Inspect public code only. Compare paths on this local Docker host so
    # identical filenames from another release cannot satisfy the check.
    directory = Path(__file__).resolve().parent
    for mount in mounts:
        target = Path(mount["Destination"])
        if target.parent == Path("/gateway"):
            base = directory.parent if target.name == "provision_apprise_push.py" else directory
            source = base / target.name
            require(not source.is_symlink() and source.is_file() and Path(mount["Source"]) == source,
                    "gateway code must come from this bundle")


def check_networks(gateway, groups):
    attached = gateway["NetworkSettings"]["Networks"]
    require(set(attached) == set(groups), "gateway network mismatch")
    seen = {gateway["Id"]}
    for name, peers in groups.items():
        network = inspect("network", name)
        require(network["Internal"] and network["Driver"] == "bridge" and
                network["Id"] == attached[name]["NetworkID"], "unapproved network type or ID")
        members = {gateway["Id"]}
        for peer in peers:
            item = inspect("container", peer)
            require(item["State"]["Running"] and item["Id"] not in seen,
                    "stopped peer or shared access across networks")
            members.add(item["Id"])
            seen.add(item["Id"])
        require(set(network["Containers"]) == members, "missing or unexpected network peer")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--gateway", required=True)
    parser.add_argument("--host", required=True, help="independently approved private DNS name")
    parser.add_argument("--sender", required=True)
    parser.add_argument("--delivery", required=True)
    app = parser.add_mutually_exclusive_group(required=True)
    app.add_argument("--caller", action="append")
    app.add_argument("--before-api", action="store_true")
    parser.add_argument("--relay", action="append", required=True)
    parser.add_argument("--additional-sender", nargs=2, action="append", default=[], metavar=("NETWORK", "CONTAINER"))
    parser.add_argument("--firebase-key", action="append", default=[])
    parser.add_argument("--ca-file")
    args = parser.parse_args()
    source = Path(__file__).resolve().parents[2] / "docker/docker-compose.notification-gateway.yml"
    try:
        image, = re.findall(r"^    image: (caronc/apprise:[0-9.]+@sha256:[a-f0-9]{64})$", source.read_text(), re.M)
        container = inspect("container", args.gateway)
        check_container(container, image, args.firebase_key, args.ca_file, args.host)
        sender = container["NetworkSettings"]["Networks"][args.sender]
        require(args.host in (sender["Aliases"] or []), "approved hostname missing from sender network")
        groups = {args.sender: args.caller or [], args.delivery: args.relay}
        require(len(groups) == 2, "networks must be distinct")
        for name, peer in args.additional_sender:
            require(name not in groups, "sender network reused")
            aliases = container["NetworkSettings"]["Networks"][name]["Aliases"]
            require(args.host in (aliases or []), "approved hostname missing from additional sender network")
            groups[name] = [peer]
        check_networks(container, groups)
        for name, role in ((args.sender, "sender"), (args.delivery, "delivery")):
            require(inspect("network", name)["Labels"].get("com.docker.compose.network") == role,
                    "incorrect sender or relay network role")
    except (AttributeError, KeyError, TypeError, OSError, ValueError, subprocess.SubprocessError):
        raise SystemExit("Gateway check failed. Verify the pinned service, isolation, mounts and approved peers.") from None
    print("Gateway matched the packaged runtime policy and declared network peers.")


if __name__ == "__main__":
    main()
