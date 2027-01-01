"""Control-plane, TLS listener and independent SMTP checks for test-notification-boundary.sh."""

import base64
import hashlib
import http.client
import json
import os
import secrets
import socket
import ssl
import sys
from email import policy
from email.parser import BytesParser
from pathlib import Path

HOST = "gateway.example.test"
RECIPIENT = "Private+Fixture@example.org"
SECOND_RECIPIENT = "Reports+Fixture@example.org"
REPORT_TITLE = "Daily report"
REPORT_BODY = "<p>Ready for review</p>"
TITLE = "private-gateway-marker"
ATTACH_TITLE = "É" + "x" * 499
BODY = "<p>Control 🐳</p>"
DATA = bytes(range(256)) * 40960  # 10 MiB
APPLE = "a" * 64
FIREBASE = "recipient:mobile"
PHONE = "+12025550101"


def check(condition, message):
    if not condition:
        raise SystemExit(message)


def prepare(folder):
    def route(key, tag, **kwargs):
        return dict(ConfigurationKey=key, Username=key, Tag=tag, Password=secrets.token_hex(32),
                    Destinations="dynamic", **kwargs)

    profiles = [
        route(key, "email", From=key + "@example.org", ProviderUser=key, ProviderPassword=secrets.token_hex(32),
              SmtpHost="smtp.example.test", AllowAttachment=key == "first")
        for key in ("first", "second")
    ]
    profiles[1]["Destinations"] = [SECOND_RECIPIENT]
    profiles.append(route("welcome", "sms", From="+12025550100", ProviderUser="AC" + "1" * 32,
                          ProviderPassword=secrets.token_hex(16)))
    for tag in ("apns", "fcm"):
        tenant = "11111111-1111-4111-8111-111111111111"
        profile = dict(TenantId=tenant, Platform=tag.title(), Profile="mobile", Revision="v1",
                       Replicas=[f"https://{HOST}:8443"])
        if tag == "apns":
            profile.update(BundleId="org.example.mobile", Environment="sandbox", GorushDomain="example.test")
        else:
            profile.update(ProjectId="wallow-lab")
        identity = "\n".join([tenant.replace("-", ""), tag, "mobile", "v1",
                              *(profile.get(k, "") for k in ("ProjectId", "BundleId", "Environment"))])
        key = "wp" + hashlib.sha256(identity.encode()).hexdigest()[:40]
        if tag == "apns":
            profiles.append(route(key, tag, Profile=profile, ProviderUser="ios", ProviderPassword=secrets.token_hex(32)))
        else:
            profiles.append(route(key, tag, Profile=profile))
            (folder / "fcm-id").write_text(key)
            (folder / "firebase.json").write_text(json.dumps(dict(
                type="service_account", project_id=profile["ProjectId"], private_key_id="test",
                client_email="fixture@example.org", private_key=(folder / "firebase.key").read_text())))
    (folder / "routes.json").write_text(json.dumps(profiles))
    credentials = {p["ConfigurationKey"]: p["Password"] for p in profiles}
    (folder / "reports.json").write_text(json.dumps({"second": credentials.pop("second")}))
    (folder / "callers.json").write_text(json.dumps(credentials))


def controls():
    return [
        dict(tag="email", template=dict(recipient=RECIPIENT), title=TITLE, body=BODY, format="html"),
        dict(tag="sms", template=dict(phone=PHONE), body="Control", format="text"),
        dict(tag="apns", template=dict(token=APPLE), title=TITLE, body="Control", format="text"),
        dict(tag="fcm", template=dict(token=FIREBASE), title=TITLE, body="Control", format="text"),
    ]


def settings():
    import tempfile
    from unittest.mock import patch
    from urllib.parse import parse_qs

    import gateway
    import requests

    # Run the pinned plugins under a second isolated policy, intercepting the
    # final prepared requests. No access to the serving configuration or WAN.
    attempts = []

    def provider(session, request, **kwargs):
        check(kwargs["verify"] and not kwargs["allow_redirects"], "Unsafe provider policy")
        attempts.append(request.url)
        status, data = 200, {}
        if request.url == "https://oauth2.googleapis.com/token":
            data = {"access_token": "fixture", "expires_in": 300, "token_type": "Bearer"}
        elif request.url == "https://fcm.googleapis.com/v1/projects/wallow-lab/messages:send":
            check(json.loads(request.body)["message"]["token"] == FIREBASE, "Wrong Firebase target")
            data = {"name": "projects/wallow-lab/messages/test"}
        elif request.url == "https://gorush-sandbox.example.test/api/push":
            notification, = json.loads(request.body)["notifications"]
            check(notification["tokens"] == [APPLE] and notification["topic"] == "org.example.mobile",
                  "Wrong Gorush target")
            data = {"success": "ok", "counts": 1, "logs": []}
        elif request.url == "https://api.twilio.com/2010-04-01/Accounts/AC" + "1" * 32 + "/Messages.json":
            fields = parse_qs(request.body, keep_blank_values=True)
            check(fields == {"To": [PHONE], "From": ["+12025550100"], "Body": ["Control"]}, "Wrong SMS target")
            status, data = 201, {"sid": "SMfixture", "status": "queued"}
        else:
            raise SystemExit("Unexpected provider")
        response = requests.Response()
        response.status_code, response.url, response.request = status, request.url, request
        response.headers["Content-Type"] = "application/json"
        response._content = json.dumps(data).encode()
        return response

    with tempfile.TemporaryDirectory() as directory, patch.dict(os.environ, APPRISE_CONFIG_DIR=directory), \
            patch.object(requests.Session, "send", provider):
        application, routes = gateway.initialize()
        from django.conf import settings

        for key, value in (("APPRISE_AUTH_REQUIRED", False), ("APPRISE_WEBHOOK_URL", "https://example.test"),
                           ("APPRISE_ALLOW_TEMPLATES", False), ("APPRISE_STATELESS_MODE", "enabled"),
                           ("APPRISE_ALLOW_URLS", "*"), ("APPRISE_ALLOW_PATHS", "*")):
            with patch.object(settings, key, value):
                try:
                    gateway.verify_settings(settings, settings.APPRISE_ALLOW_SERVICES)
                except ValueError:
                    continue
                raise SystemExit("Unsafe setting admitted")
        for payload in controls()[1:]:
            path, = [key for key, (_, route) in routes.items() if route["Tag"] == payload["tag"]]
            auth, route = routes[path]
            normalized = gateway.notification(route, payload)
            check(normalized == payload, "Incorrect reconstructed fields")
            status, _ = gateway.api(application, path, auth, normalized)
            check(status == 200, "Native or SMS provider capture failed")
    check(len(attempts) == 4, "Missing or repeated provider request")
    print("Verified effective policy and single-target Twilio, Gorush and Firebase requests with synthetic replies")


def form(recipient=RECIPIENT):
    boundary = "f00d-1234"
    data = bytearray()
    for field, value in (("tag", "email"), ('"template[recipient]"', recipient), ("body", BODY), ("format", "html")):
        data.extend(f"--{boundary}\r\nContent-Type: text/plain; charset=utf-8\r\n"
                    f"Content-Disposition: form-data; name={field}\r\n\r\n{value}\r\n".encode())
    name = base64.b64encode("Résumé.bin".encode()).decode()
    data.extend(f'--{boundary}\r\nContent-Type: application/octet-stream\r\n'
                f'Content-Disposition: form-data; name=attach; filename="=?utf-8?B?{name}?="; '
                f"filename*=utf-8''R%C3%A9sum%C3%A9.bin\r\n\r\n".encode())
    data.extend(DATA)
    data.extend(f"\r\n--{boundary}--\r\n".encode())
    return [('Content-Type', f'multipart/form-data; boundary="{boundary}"'),
            ("X-Apprise-Title", ATTACH_TITLE.encode())], bytes(data)


def sender(accept, reports):
    context = ssl.create_default_context(cafile="/run/gateway.crt")
    credentials = json.loads(Path("/run/callers.json").read_text())
    first, second = "first", "second"
    if reports:
        check(list(credentials) == [second], "Reports app can see another account")
    else:
        check(second not in credentials, "Wallow can see the reports account")
        _, welcome, apple, firebase = credentials
    email, sms, apns, fcm = controls()
    for host, port in ((HOST, 8000), ("smtp.example.test", 465)):
        try:
            with socket.create_connection((host, port), timeout=3):
                raise SystemExit("Unexpected caller path around ingress")
        except OSError:
            pass
    with socket.create_connection((HOST, 8443), timeout=5) as client:
        client.sendall(b"GET /healthz HTTP/1.1\r\nHost: example.test\r\n\r\n")
        try:
            check(not client.recv(1), "Plain HTTP exposed")
        except OSError:
            pass

    def send(code, payload=email, *, route=first, user=None, path=None, headers=(), raw=None, upload=None):
        client = http.client.HTTPSConnection(HOST, 8443, context=context, timeout=60)
        try:
            client.putrequest("POST", path or "/notify/" + route)
            client.putheader("Accept", "application/json")
            login = user or route
            if login in credentials:
                token = base64.b64encode(f"{login}:{credentials[login]}".encode())
                client.putheader("Authorization", b"Basic " + token)
            if upload:
                extra, data = upload
            else:
                extra = [("Content-Type", "application/json")]
                data = raw or json.dumps(payload).encode()
            for key, value in [*extra, *headers]:
                client.putheader(key, value)
            client.putheader("Content-Length", str(len(data)))
            client.endheaders(data)
            response = client.getresponse()
            check(response.status == code, f"Expected HTTP {code}, received {response.status}")
            check(response.read() == (b'{"error":null,"details":[]}' if code == 200 else b""), "Unsafe outcome")
            check(not response.getheader("Set-Cookie") and (code == 400 or response.getheader("Cache-Control") == "no-store"),
                  "Unexpected session or caching")
        finally:
            client.close()

    if reports:
        report = dict(email, title=REPORT_TITLE, body=REPORT_BODY, template=dict(recipient=SECOND_RECIPIENT))
        if accept:
            send(200, report, route=second)
            print("Reports app submitted through its dedicated sender")
        else:
            send(403, report, route=first, user=second)
            send(422, email, route=second)
            headers, data = form(SECOND_RECIPIENT)
            send(415, upload=(headers, data.replace(DATA, b"private")), route=second)
        return

    if accept:
        headers, data = form()
        send(200)
        send(200, upload=(headers, data))
        send(424, dict(email, template=dict(recipient="rejected@example.net")))
        print("TLS outcomes sanitized, including downstream SMTP rejection")
        return

    for path in ("/notify", "/notify/first?tag=all", "/notify/first?", "/notify/%66irst", "/notify/first/",
                 "/get/first", "/auth/first", "/add/first", "/status", "/json/urls/first", "/notify/absent"):
        send(404, path=path)
    for route, login in ((second, first), (first, "unknown"), (apple, firebase), (welcome, first)):
        send(403, route=route, user=login)
    for header in (("X-Apprise-Tag", "all"), ("X-Apprise-URL", "mailto://other"),
                   ("X-Forwarded-Host", "elsewhere"), ("Accept", "text/event-stream"),
                   ("Content-Type", "application/json"), ("X-Apprise-Config-ID", second)):
        send(400 if header[0] == 'Content-Type' else 422, headers=[header])
    send(415, headers=[("X-Apprise-Title", TITLE)])
    send(422, raw=b'{"tag":"email",' + json.dumps(email).encode()[1:])
    send(422, raw=json.dumps(email).replace('"recipient":', '"recipient":"second@example.org","recipient":').encode())
    for change in (dict(tag="email,all"), dict(tag="all"), dict(template={}),
                   dict(template=dict(recipient="a@example.org,b@example.org")),
                   dict(template=dict(recipient=RECIPIENT, sender="second@example.org")),
                   dict(urls="mailto://other"), dict(attach="https://example.test/file"),
                   dict(tag=["email"]), dict(stream=True), dict(webhook="https://example.test/"),
                   dict(title="hello\r\nBcc: second@example.org"), dict(format="text")):
        send(422, dict(email, **change))
    for number in ("+12025550100", "+1234", "+123456789012345", PHONE + "," + PHONE, "+١٢٠٢٥٥٥٠١٠١"):
        send(422, dict(sms, template=dict(phone=number)), route=welcome)
    send(422, dict(sms, title=TITLE), route=welcome)
    send(422, dict(apns, template=dict(token=FIREBASE)), route=apple)
    for token in ("#topic", FIREBASE + "," + FIREBASE, APPLE):
        send(422, dict(fcm, template=dict(token=token)), route=firebase)
    send(422, dict(fcm, project="other"), route=firebase)
    headers, data = form()
    small = data.replace(DATA, b"private")
    send(422, upload=(headers, small.replace(b"name=body", b"name=tag")))
    send(422, upload=(headers, small.replace(b"name=attach", b"name=attach_url")))
    send(422, upload=(headers, small.replace(b"name=attach", b"name=attach; name=other")))
    send(422, upload=(headers, data.replace(DATA, DATA + b"x")))
    print("Denied swapped credentials, listener bypass, headers, queries, lists, tag expressions and unsafe uploads")


def receipts():
    client = http.client.HTTPConnection("smtp", 8025, timeout=10)

    def get(path):
        client.request("GET", "/api/v1/" + path)
        response = client.getresponse()
        check(response.status == 200, "Mailpit evidence unavailable")
        return response.read()

    page = json.loads(get("messages"))
    check(page["total"] == len(page["messages"]) == 3, "Missing or duplicate receipt")
    actual = []
    for entry in page["messages"]:
        item = BytesParser(policy=policy.default).parsebytes(get("message/" + entry["ID"] + "/raw"))
        sender = item["From"].addresses[0].addr_spec
        recipient = SECOND_RECIPIENT if sender == "second@example.org" else RECIPIENT
        check(item["Return-Path"] == f"<{sender}>" and f"for <{recipient}>;" in item["Received"]
              and [a.addr_spec for a in item["To"].addresses] == [recipient] and len(item["From"].addresses) == 1
              and "Bcc" not in item and "Cc" not in item, "Invalid envelope or address")
        body = REPORT_BODY if sender == "second@example.org" else BODY
        check(item.get_body(("html",)).get_content().strip() == body, "Incorrect HTML")
        actual.append((sender, str(item["Subject"])))
        files = list(item.iter_attachments())
        if item["Subject"] == ATTACH_TITLE:
            check(len(files) == 1 and files[0].get_filename() == "Résumé.bin"
                  and files[0].get_content_type() == "application/octet-stream"
                  and files[0].get_payload(decode=True) == DATA, "Attachment changed")
        else:
            check(not files, "Unexpected attachment")
    check(sorted(actual) == sorted([("first@example.org", TITLE), ("second@example.org", REPORT_TITLE),
                                    ("first@example.org", ATTACH_TITLE)]), "Unexpected sender or subject")
    # The pinned /status leaves its empty health-check sentinel behind.
    for path in Path("/attach").rglob("*"):
        check(path.name == ".tmp_hc" and path.stat().st_size == 0, "Temporary uploads survived delivery")
    check(not any(p.is_file() and p.stat().st_size for p in Path("/tmp").rglob("*")), "Retained temporary data")
    print("Exactly three SMTP receipts from two senders, including one 10 MiB binary file and Unicode subject")


def logs(folder):
    data = (folder / "log").read_text()
    count = data.splitlines().count("gateway submission")
    check(count == int(sys.argv[3]), "Unexpected upstream submission count")
    print(f"Observed {count} upstream submissions")
    routes = json.loads((folder / "routes.json").read_text())
    markers = [RECIPIENT, SECOND_RECIPIENT, TITLE, BODY, REPORT_TITLE, REPORT_BODY, PHONE, APPLE, FIREBASE,
               "example.org", "example.net", "Basic "]
    for route in routes:
        markers.extend([route["Password"], route.get("ProviderPassword", "absent-password")])
    check(not any(marker in data for marker in markers), "Gateway diagnostics leaked private data")
    print("No synthetic markers or credentials in gateway logs")


if __name__ == "__main__":
    action = sys.argv[1]
    if action in ("prepare", "logs"):
        {"prepare": prepare, "logs": logs}[action](Path(sys.argv[2]))
    else:
        if action in ("accept", "reject"):
            sender(action == "accept", sys.argv[2] == "reports")
        else:
            {"receipts": receipts, "settings": settings}[action]()
