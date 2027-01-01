"""Send-only TLS boundary. The pinned Apprise WSGI application has no listener."""

import base64
import hmac
import io
import json
import logging
import os
import re
import secrets
import unicodedata
from email.header import decode_header
from http import HTTPStatus
from pathlib import Path
from urllib.parse import quote, unquote_to_bytes

import apprise
import requests
from apprise.utils.parse import is_email
from gunicorn.workers.sync import SyncWorker

import provision_apprise_push as push

MIB = 1024 * 1024
FIREBASE = Path("/run/firebase")
PASSWORD = r"[A-Za-z0-9_-]{32,255}"
PHONE = r"\+[1-9][0-9]{9,13}"
MAILBOX = r"[A-Za-z0-9_+%-]+(?:\.[A-Za-z0-9_+%-]+)*@" + push.DOMAIN
FIELDS = {"email": "recipient", "sms": "phone", "fcm": "token", "apns": "token"}
SERVICES = {"email": "mailtos", "sms": "twilio", "fcm": "fcm", "apns": "gorushs"}
HEADERS = {"HTTP_HOST", "HTTP_AUTHORIZATION", "HTTP_ACCEPT", "HTTP_ACCEPT_ENCODING", "HTTP_CONNECTION",
           "HTTP_USER_AGENT", "HTTP_TRACEPARENT", "HTTP_TRACESTATE", "HTTP_BAGGAGE", "HTTP_X_APPRISE_TITLE"}


class GatewayWorker(SyncWorker):
    def handle_error(self, req, client, addr, exc):
        # Gunicorn's default HTTP parser errors can echo request lines or headers.
        try:
            client.sendall(b"HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Length: 0\r\n\r\n")
        except OSError:
            pass


def require(condition):
    if not condition:
        raise ValueError("Rejected by gateway policy")


def parse(data):
    return json.loads(data.decode("utf-8"), object_pairs_hook=push.unique_fields)


def basic(user, password):
    return "Basic " + base64.b64encode(f"{user}:{password}".encode()).decode()


def mailbox(value):
    require(isinstance(value, str) and len(value) <= 254 and value.find("@") <= 64
            and "." in value.partition("@")[2] and len(value.rsplit(".", 1)[-1]) >= 2
            and re.fullmatch(MAILBOX, value, re.ASCII | re.IGNORECASE))
    # The plugin falls back to its own sender if no recipient survives parsing.
    require(is_email(value)["full_email"] == value.split("@")[0] + "@" + value.split("@")[1].lower())


def destination(route, value):
    tag = route["Tag"]
    require(isinstance(value, str) and 0 < len(value) <= 1024)
    if tag == "email":
        mailbox(value)
    elif tag == "sms":
        require(re.fullmatch(PHONE, value) and value != route["From"])
    elif tag == "fcm":
        require(re.fullmatch(r"[A-Za-z0-9_-]+:[A-Za-z0-9_-]+", value))
    else:
        require(re.fullmatch(r"[A-Fa-f0-9]{64}", value))


def profile(route):
    """Compile one operator-owned destination. No arbitrary Apprise YAML or URLs."""
    tag = route["Tag"]
    key = route["ConfigurationKey"]
    fields = {"ConfigurationKey", "Username", "Password", "Tag", "Destinations"}
    if tag in ("fcm", "apns"):
        fields.add("Profile")
        if tag == "apns":
            fields.update(("ProviderUser", "ProviderPassword"))
        require(set(route) == fields)
        plan = push.plan(route["Profile"])
        require(plan["ConfigurationKey"] == key == route["Username"] and plan["Tag"] == tag)
        require("https://" + os.environ["GATEWAY_HOST"] + ":8443" in route["Profile"]["Replicas"])
        if tag == "fcm":
            return push.route_yaml(route["Profile"], key, FIREBASE)
        try:
            os.environ["APPRISE_GORUSH_USER"] = route["ProviderUser"]
            os.environ["APPRISE_GORUSH_PASSWORD"] = route["ProviderPassword"]
            os.environ["APPRISE_PUSH_PASSWORD"] = route["Password"]
            return push.route_yaml(route["Profile"], key, FIREBASE)
        finally:
            for name in ("APPRISE_GORUSH_USER", "APPRISE_GORUSH_PASSWORD", "APPRISE_PUSH_PASSWORD"):
                os.environ.pop(name, None)

    fields.update(("From", "ProviderUser", "ProviderPassword"))
    user, password, sender = route["ProviderUser"], route["ProviderPassword"], route["From"]
    require(re.fullmatch(PASSWORD, password))
    if tag == "email":
        require(set(route) == fields | {"SmtpHost", "AllowAttachment"} and type(route["AllowAttachment"]) is bool)
        mailbox(sender)
        host = route["SmtpHost"]
        require(re.fullmatch(push.DOMAIN, host) and re.fullmatch(push.NAME, user))
        url = (f"mailtos://{user}:{password}@{host}:465?smtp={host}&mode=ssl&verify=yes"
               f"&from={quote(sender)}&retry=0")
    else:
        require(tag == "sms" and set(route) == fields and re.fullmatch(r"AC[0-9a-fA-F]{32}", user)
                and re.fullmatch(PHONE, sender) and len(sender) >= 12)
        url = f"twilio://{user}:{password}@{sender}?retry=0&overflow=upstream&redirect=no"
    field = FIELDS[tag]
    return f"""template:
  - {field}
urls:
  - {url}:
      - tag: {tag}
        to: ${{{field.upper()}}}
"""


def api(application, path, auth, payload=None, attachment=None):
    """Create a fresh WSGI request from validated fields, without caller headers."""
    headers = {"Accept": "application/json", "Authorization": auth}
    if attachment:
        headers["X-Apprise-Title"] = payload["title"].encode().decode("latin1")
        body = dict(tag="email", format="html", body=payload["body"])
        body["template[recipient]"] = payload["template"]["recipient"]
        request = requests.Request("POST", "https://localhost", data=body, files={"attach": attachment})
    else:
        request = requests.Request("GET" if payload is None else "POST", "https://localhost", json=payload)
    prepared = request.prepare()
    data = prepared.body or b""
    environ = {
        "REQUEST_METHOD": prepared.method, "PATH_INFO": path, "QUERY_STRING": "", "SCRIPT_NAME": "",
        "SERVER_NAME": "localhost", "SERVER_PORT": "443", "SERVER_PROTOCOL": "HTTP/1.1",
        "REMOTE_ADDR": "127.0.0.1", "HTTP_HOST": "localhost", "CONTENT_LENGTH": str(len(data)),
        "CONTENT_TYPE": prepared.headers.get("Content-Type", ""), "wsgi.input": io.BytesIO(data),
        "wsgi.errors": io.StringIO(), "wsgi.url_scheme": "https", "wsgi.version": (1, 0),
        "wsgi.multithread": False, "wsgi.multiprocess": True, "wsgi.run_once": False,
        **{"HTTP_" + k.upper().replace("-", "_"): v for k, v in headers.items()},
    }
    if path.startswith("/notify/"):
        # Count submissions independently of their result. Never log the path,
        # destination, credential, payload, provider diagnostics or response.
        print("gateway submission", flush=True)
    response = application(environ, lambda status, headers: None)
    try:
        if response.status_code != 200:
            return response.status_code, None
        require(response["Content-Type"].split(";")[0] == "application/json")
        return 200, parse(b"".join(response))
    finally:
        response.close()


def provision(application, config, admin):
    def check(path, data=None, auth=admin, expected=200):
        status, result = api(application, path, auth, data)
        require(status == expected)
        return result

    status = check("/status")
    require(status["privilege"] == "admin" and status["stateful_enabled"] and not status["stateless_enabled"]
            and "reminders_enabled" not in status and status["max_attachments"] == 1
            and status["attach_size"] == 10 * MIB)
    check("/notify", {"body": "disabled"}, expected=403)
    routes = {}
    users = {os.environ["APPRISE_USER"]}
    passwords = {os.environ["APPRISE_PASSWORD"]}
    for route in config:
        key, tag = route["ConfigurationKey"], route["Tag"]
        user, password = route["Username"], route["Password"]
        require(re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_-]{0,99}", key) and "/notify/" + key not in routes
                and re.fullmatch(push.NAME, user) and user not in users
                and re.fullmatch(PASSWORD, password) and password not in passwords)
        users.add(user)
        passwords.add(password)
        if "ProviderPassword" in route:
            require(route["ProviderPassword"] not in passwords)
            passwords.add(route["ProviderPassword"])
        allowed = route["Destinations"]
        if allowed != "dynamic":
            require(isinstance(allowed, list) and allowed)
            for value in allowed:
                destination(route, value)

        sender = basic(user, password)
        yaml = profile(route)
        check("/add/" + key, {"format": "yaml", "config": yaml})
        check("/auth/" + key, {"access": "locked", "username": user, "password": password})
        auth = check("/auth/" + key, auth=sender)
        require(auth["username"] == user and auth["access"] == "locked")
        check("/json/urls/" + key, auth=sender, expected=403)
        check("/add/" + key, {"format": "yaml", "config": yaml}, auth=sender, expected=403)
        check("/json/urls/" + key, auth="", expected=401)
        saved = check("/json/urls/" + key)
        require(saved["tags"] == [tag] and len(saved["urls"]) == 1)
        entry = saved["urls"][0]
        require(entry["template"] == {FIELDS[tag]: None} and entry["enabled"] is True
                and entry["optional"] is False and str(entry["retry"]) == "0")
        routes["/notify/" + key] = sender, route
    return routes


def initialize():
    """Bootstrap only from the read-only manifest, into a fresh private tmpfs."""
    logging.disable(logging.CRITICAL)
    config = parse(Path("/run/routes.json").read_bytes())
    require(isinstance(config, list) and config and re.fullmatch(push.DOMAIN, os.environ["GATEWAY_HOST"]))
    os.environ["SECRET_KEY"] = secrets.token_hex(32)
    os.environ["APPRISE_USER"] = secrets.token_hex(16)
    os.environ["APPRISE_PASSWORD"] = secrets.token_hex(32)
    services = ",".join(sorted({SERVICES[r["Tag"]] for r in config}))
    os.environ["APPRISE_ALLOW_SERVICES"] = services

    from core.wsgi import application
    from django.conf import settings

    verify_settings(settings, services)
    admin = basic(os.environ["APPRISE_USER"], os.environ["APPRISE_PASSWORD"])
    return application, provision(application, config, admin)


def verify_settings(settings, services):
    from core.version import __version__ as api_version

    require(api_version == apprise.__version__ == "2.5.0" and not settings.DEBUG
            and settings.APPRISE_AUTH_REQUIRED and settings.APPRISE_CONFIG_LOCK and settings.APPRISE_API_ONLY
            and settings.APPRISE_ALLOW_TEMPLATES and settings.APPRISE_STATELESS_MODE == "disabled"
            and not settings.APPRISE_REMINDER_ENABLED and not settings.APPRISE_WEBHOOK_URL
            and not settings.APPRISE_ALLOW_URLS and settings.APPRISE_REJECT_URLS == "*"
            and settings.APPRISE_ALLOW_PATHS == str(FIREBASE) and settings.APPRISE_ALLOW_SERVICES == services
            and settings.APPRISE_STORAGE_MODE == "memory" and settings.DATA_UPLOAD_MAX_MEMORY_SIZE == 11 * MIB)


def utf16_length(value):
    return len(value.encode("utf-16-le")) // 2


def valid_text(value, limit, allowed):
    require(isinstance(value, str) and 0 < utf16_length(value) <= limit and value == value.strip()
            and all(unicodedata.category(c) != "Cc" or c in allowed for c in value))


def notification(route, payload):
    tag = route["Tag"]
    field = FIELDS[tag]
    fmt = "html" if tag == "email" else "text"
    keys = {"tag", "template", "format", "body"}
    if tag != "sms":
        keys.add("title")
    require(isinstance(payload, dict) and payload.keys() == keys and payload["tag"] == tag
            and payload["format"] == fmt and isinstance(payload["template"], dict)
            and payload["template"].keys() == {field})
    value = payload["template"][field]
    destination(route, value)
    require(route["Destinations"] == "dynamic" or value in route["Destinations"])
    body = payload["body"]
    result = dict(tag=tag, template={field: value}, format=fmt, body=body)
    if tag == "sms":
        valid_text(body, 1600, "\n\r\f")
        require("\ufffd" not in body)
    elif tag == "email":
        title = payload["title"]
        require(isinstance(title, str) and title.strip() and utf16_length(title) <= 500
                and all(unicodedata.category(c) not in {"Cc", "Zl", "Zp"} for c in title))
        require(isinstance(body, str) and body.strip() and "\0" not in body)
        body.encode("utf-8")
        result["title"] = title
    else:
        title = payload["title"]
        valid_text(title, 200, "\n\r")
        valid_text(body, 4000, "\n\r")
        require(len(json.dumps(dict(title=title, body=body), separators=(",", ":"))) <= 3968)
        result["title"] = title
    return result


def upload(disposition, mime, data):
    # .NET emits a legacy filename plus the RFC 5987 UTF-8 spelling.
    match = re.fullmatch(r'form-data; name=attach; filename=("[^"]+"|[\w.+-]+); filename\*=utf-8\x27\x27([\w.%+-]+)',
                         disposition, re.ASCII | re.IGNORECASE)
    require(match and len(data) <= 10 * MIB)
    name = unquote_to_bytes(match[2]).decode("utf-8")
    require(name and utf16_length(name) <= 250 and name[0].isalnum() and name[-1] not in " ."
            and all(c in " _+.,()-" or unicodedata.category(c)[0] in "LNM" for c in name))
    legacy, = decode_header(match[1].strip('"'))
    require((legacy[0].decode("utf-8") if isinstance(legacy[0], bytes) else legacy[0]) == name)
    require(re.fullmatch(r"(application|audio|font|image|model|text|video)/[a-z0-9][a-z0-9!#$&^_.+-]{0,126}",
                         mime, re.ASCII | re.IGNORECASE))
    if mime.lower() == "application/octet-stream" and "." in name:
        require(name.lower().endswith((".bin", ".dat")))
    return name, data, mime


def multipart(content_type, title, data):
    # Accept only MultipartFormDataContent's five fixed parts. Never forward raw
    # framing, caller-selected headers, attachment references or URL fields.
    match = re.fullmatch(r'multipart/form-data; boundary="([a-zA-Z0-9-]{1,70})"', content_type)
    require(match and title)
    delimiter = b"--" + match[1].encode()
    parts = data.split(delimiter, 7)
    require(len(parts) == 7 and not parts[0] and parts[-1] == b"--\r\n")
    fields = {}
    file = None
    for part in parts[1:-1]:
        require(part.startswith(b"\r\n") and part.endswith(b"\r\n"))
        raw_headers, separator, value = part[2:-2].partition(b"\r\n\r\n")
        require(separator and len(raw_headers) <= 4096)
        lines = raw_headers.decode("ascii").split("\r\n")
        headers = dict(line.split(": ", 1) for line in lines)
        require(len(lines) == 2 and headers.keys() == {"Content-Disposition", "Content-Type"})
        disposition, mime = headers["Content-Disposition"], headers["Content-Type"]
        if mime == "text/plain; charset=utf-8":
            match = re.fullmatch(r'form-data; name=(tag|format|body|"template\[recipient\]")', disposition)
            require(match and match[1] not in fields)
            fields[match[1]] = value.decode("utf-8")
        else:
            require(file is None)
            file = upload(disposition, mime, value)
    require(file and utf16_length(fields["body"]) <= 32768)
    fields["template"] = {"recipient": fields.pop('"template[recipient]"')}
    fields["title"] = title.encode("latin1").decode("utf-8")
    return fields, file


def submit(environ, application, routes):
    path = environ["RAW_URI"]
    if environ["wsgi.url_scheme"] != "https" or environ["HTTP_HOST"] != os.environ["GATEWAY_HOST"] + ":8443":
        return 403
    if path == "/healthz" and environ["REQUEST_METHOD"] == "GET":
        return 204
    if environ["REQUEST_METHOD"] != "POST" or path not in routes:
        return 404
    auth, route = routes[path]
    if not hmac.compare_digest(auth.encode(), environ.get("HTTP_AUTHORIZATION", "").encode()):
        return 403
    if any(k.startswith("HTTP_") and k not in HEADERS for k in environ) or environ.get("HTTP_ACCEPT") != "application/json":
        return 422
    length = int(environ["CONTENT_LENGTH"])
    if not 0 < length <= 11 * MIB:
        return 413
    data = environ["wsgi.input"].read(length)
    require(len(data) == length)
    title = environ.get("HTTP_X_APPRISE_TITLE")
    mime = environ["CONTENT_TYPE"]
    if mime == "application/json" and title is None:
        payload, attachment = parse(data), None
    elif route.get("AllowAttachment") and mime.startswith("multipart/form-data;"):
        payload, attachment = multipart(mime, title, data)
    else:
        return 415
    normalized = notification(route, payload)
    try:
        status, result = api(application, path, auth, normalized, attachment)
        if status in (401, 403, 404, 424):
            return status
        if status == 200 and result.keys() == {"error", "details"} and result["error"] is None \
                and isinstance(result["details"], list) and all(
                    isinstance(line, list) and len(line) == 3 and all(isinstance(v, str) for v in line)
                    for line in result["details"]):
            return 200
    except Exception:
        pass  # No second attempt or diagnostics once dispatch may have begun.
    return 502


def create_gateway():
    try:
        application, routes = initialize()
    except Exception:
        raise SystemExit("Gateway startup refused. Check private settings, mounts and enrolled routes.") from None

    def gateway(environ, start_response):
        try:
            status = submit(environ, application, routes)
        except (KeyError, TypeError, ValueError, RecursionError):
            status = 422
        except Exception:
            status = 502
        body = b'{"error":null,"details":[]}' if status == 200 else b""
        start_response(f"{status} {HTTPStatus(status).phrase}", [
            ("Content-Length", str(len(body))), ("Content-Type", "application/json"), ("Cache-Control", "no-store")])
        return [body]

    return gateway
