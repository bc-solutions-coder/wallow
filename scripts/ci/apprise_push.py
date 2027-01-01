"""Isolated native push fixture. Capture final requests without contacting providers."""

import base64
import json
import logging
import os
import secrets
import sys
import time
from pathlib import Path
from unittest.mock import patch
from urllib.parse import parse_qs
from wsgiref.simple_server import make_server

import apprise
import requests
from apprise_smoke import API, api_version, check
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import padding, rsa

import provision_apprise_push as ops

KEYS = Path("/tmp/push-keys")
BASE = dict(TenantId="11111111-1111-4111-8111-111111111111", Revision="v1", Profile="mobile",
            Replicas=["https://apprise.example.org"])
APPLE = dict(BASE, Platform="Apns", BundleId="com.wallow.mobile", GorushDomain="example.org")
PROFILES = [
    dict(BASE, Platform="Fcm", ProjectId="wallow-lab"),
    dict(BASE, Platform="Fcm", ProjectId="other-lab", TenantId="22222222-2222-4222-8222-222222222222"),
    dict(APPLE, Environment="sandbox"),
    dict(APPLE, Environment="production", Revision="v2"),
]
GORUSH = ("ios", "fixture-" + "x" * 32)


def local_gateway(session, method, url, **kwargs):
    # Exercise the production provisioner on the loopback-only test endpoint.
    if not url.startswith(BASE["Replicas"][0] + "/"):
        raise OSError("Unreachable replica")
    return original_request(session, method, API + url.removeprefix(BASE["Replicas"][0]), **kwargs)


original_request = requests.Session.request


def expect_failure(operation, profile):
    try:
        ops.apply(operation, profile, keys=KEYS)
    except ValueError:
        return
    raise SystemExit("Unsafe configuration unexpectedly accepted")


def verify_effective_settings():
    valid = {"enabled": True, "optional": False, "retry": "0", "template": {"token": None}}
    ops.verify_entry(valid)
    ops.verify_entry(dict(valid, retry=0))
    for change in (dict(enabled=False), dict(retry="1"), dict(retry=False), dict(optional=True),
                   dict(template={}), dict(template={"token": "default"})):
        try:
            ops.verify_entry({**valid, **change})
        except ValueError:
            continue
        raise SystemExit("Unsafe gateway settings were accepted")


@patch.object(requests.Session, "request", local_gateway)
def manage(operation):
    verify_effective_settings()
    print(f"Apprise API {api_version}, core {apprise.__version__}")
    check(api_version == apprise.__version__ == "2.5.0", "Unexpected Apprise versions")
    os.environ["APPRISE_GORUSH_USER"], os.environ["APPRISE_GORUSH_PASSWORD"] = GORUSH
    for profile in PROFILES:
        key = ops.plan(profile)["Username"]
        password = os.environ["APPRISE_TEST_SENDER_PASSWORD"] + key
        os.environ["APPRISE_PUSH_PASSWORD"] = password
        if operation == "provision":
            expect_failure("check", profile)
            ops.apply("provision", profile, keys=KEYS)
            ops.apply("provision", profile, keys=KEYS)
            with patch.dict(os.environ, APPRISE_PUSH_PASSWORD=secrets.token_hex(32)):
                expect_failure("provision", profile)
            if profile["Platform"] == "Apns":
                expect_failure("provision", dict(profile, GorushDomain="other.example.org"))
            else:
                with patch.object(Path, "read_text", return_value='{"type":"service_account","project_id":"wrong"}'):
                    expect_failure("check", profile)
            ops.apply("check", profile, keys=KEYS)
        else:
            # Failure of the first replica must not prevent removal from the next.
            expect_failure("revoke", dict(profile, Replicas=["https://offline.example.org", *profile["Replicas"]]))
            expect_failure("check", profile)
            ops.apply("revoke", profile, keys=KEYS)
    print("Gateway profiles " + ("verified" if operation == "provision" else "revoked"))


def accounts():
    KEYS.mkdir(mode=0o700, exist_ok=True)
    result = {}
    for profile in PROFILES:
        if profile["Platform"] == "Fcm":
            project = profile["ProjectId"]
            key = rsa.generate_private_key(65537, 2048)
            account = dict(type="service_account", project_id=project, client_email=f"{project}@example.org",
                           private_key_id=project, private_key=key.private_bytes(
                               serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                               serialization.NoEncryption()).decode())
            (KEYS / (ops.plan(profile)["ConfigurationKey"] + ".json")).write_text(json.dumps(account))
            result[project] = key.public_key()
    return result


def decode(segment):
    return base64.urlsafe_b64decode(segment + "==")


def verify_oauth(request, keys):
    fields = parse_qs(request.body, strict_parsing=True)
    grant = "urn:ietf:params:oauth:grant-type:jwt-bearer"
    ops.require(fields["grant_type"] == [grant], "Wrong OAuth flow")
    header, claims, signature = fields["assertion"][0].split(".")
    metadata, payload = json.loads(decode(header)), json.loads(decode(claims))
    project = metadata["kid"]
    keys[project].verify(decode(signature), (header + "." + claims).encode(), padding.PKCS1v15(), hashes.SHA256())
    ops.require(metadata["alg"] == "RS256" and payload["iss"] == f"{project}@example.org"
                and payload["aud"] == ops.OAUTH and payload["scope"] == "https://www.googleapis.com/auth/firebase.messaging"
                and payload["iat"] <= time.time() < payload["exp"], "Wrong OAuth claims")
    return project


def serve():
    logging.disable(logging.CRITICAL)
    os.environ["SECRET_KEY"] = secrets.token_hex(32)
    from core.wsgi import application

    keys = accounts()
    grants = {}
    observed = {"attempts": 0, "oauth": [], "messages": [], "errors": 0}

    def provider(request, kwargs):
        ops.require(request.method == "POST" and kwargs["verify"], "Expected POST over verified TLS")
        ops.require(not kwargs["allow_redirects"], "Redirects enabled")
        if request.url == ops.OAUTH:
            project = verify_oauth(request, keys)
            observed["oauth"].append(project)
            grants[project] = secrets.token_hex(32)
            # Expire within the plugin's clock skew to exercise refresh.
            return 200, {"access_token": grants[project], "expires_in": 1, "token_type": "Bearer"}

        payload = json.loads(request.body)
        auth = request.headers["Authorization"]
        if request.url.startswith("https://fcm.googleapis.com/"):
            project = request.url.split("/")[5]
            ops.require(request.url == f"https://fcm.googleapis.com/v1/projects/{project}/messages:send"
                        and auth == "Bearer " + grants.pop(project), "Wrong project or bearer")
            message = payload["message"]
            token = message["token"]
            ops.require("topic" not in message and "condition" not in message and isinstance(token, str),
                        "Expected a single Firebase token")
            observed["messages"].append(dict(target=project, token=token, **message["notification"]))
            if token.startswith("rejected:"):
                return 404, {"error": {"message": "UNREGISTERED"}}
            if token.startswith("throttled:"):
                return 429, {"error": {"message": "QUOTA_EXCEEDED"}}
            return 200, {"name": f"projects/{project}/messages/test"}

        hosts = {f"https://gorush-{env}.example.org/api/push": env for env in ("sandbox", "production")}
        environment = hosts[request.url]
        ops.require(auth == "Basic " + base64.b64encode(":".join(GORUSH).encode()).decode(), "Wrong Gorush login")
        notification, = payload["notifications"]
        token, = notification["tokens"]
        ops.require(notification["platform"] == 1 and notification["topic"] == APPLE["BundleId"],
                    "Wrong platform or bundle")
        observed["messages"].append(dict(target=environment, token=token, title=notification["title"],
                                         body=notification["message"]))
        failed = [{"type": "failed-push", "token": token, "error": "BadDeviceToken"}] if token == "f" * 64 else []
        return 200, {"success": "ok", "counts": 1, "logs": failed}

    def capture(session, request, **kwargs):
        try:
            status, content = provider(request, kwargs)
        except Exception:
            observed["errors"] += 1
            raise
        response = requests.Response()
        response.request, response.url, response.status_code = request, request.url, status
        response.headers["Content-Type"] = "application/json"
        response._content = json.dumps(content).encode()
        return response

    def observe(environ, start_response):
        if environ["PATH_INFO"] == "/__push" and environ["REQUEST_METHOD"] == "GET":
            start_response("200 OK", [("Content-Type", "application/json")])
            return [json.dumps(observed).encode()]
        if environ["PATH_INFO"].startswith("/notify"):
            observed["attempts"] += 1
        return application(environ, start_response)

    with patch.object(requests.Session, "send", capture), make_server("0.0.0.0", 8000, observe) as server:
        server.serve_forever()


if __name__ == "__main__":
    if len(sys.argv) == 2:
        manage(sys.argv[1])
    else:
        serve()
