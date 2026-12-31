"""Run real Apprise API and core with a synthetic Twilio HTTP boundary on an internal network."""

import json
import logging
import os
import secrets
import sys
from unittest.mock import patch
from urllib.parse import parse_qs
from wsgiref.simple_server import make_server

import apprise
import requests
from apprise_smoke import api, api_version, check

SID = "AC" + "1" * 32
ROUTE = f"""
template:
  - phone
urls:
  - twilio://{SID}:fake123@+12025550100?retry=0&overflow=upstream:
      - tag: sms
        to: ${{PHONE}}
"""


def provision():
    print(f"Apprise API {api_version}, core {apprise.__version__}")
    check(api_version == apprise.__version__ == "2.5.0", "Unexpected Apprise versions")
    admin = (os.environ["APPRISE_USER"], os.environ["APPRISE_PASSWORD"])
    sender = ("wallow", os.environ["APPRISE_TEST_SENDER_PASSWORD"])
    status = api("/status", admin)
    check(status["stateful_enabled"] and not status["stateless_enabled"], "Expected saved routes only")
    route = {"format": "yaml", "config": ROUTE}
    api("/add/wallowsms", admin, route)
    api("/auth/wallowsms", admin, {
        "access": "locked", "username": sender[0], "password": sender[1],
    })
    api("/json/urls/wallowsms", sender, expected=403)
    api("/add/wallowsms", sender, route, expected=403)
    saved = api("/json/urls/wallowsms", admin)
    check(len(saved["urls"]) == 1 and saved["tags"] == ["sms"], "Expected one saved SMS route")
    print("Locked SMS login and single Twilio route verified")


def serve():
    # Use one in-memory observer for this disposable test. Keep plugin diagnostics
    # (which can contain destinations or message bodies) out of container logs.
    logging.disable(logging.CRITICAL)
    os.environ["SECRET_KEY"] = secrets.token_hex(32)
    from core.wsgi import application

    messages = []
    attempts = 0

    def capture(session, request, **kwargs):
        # Intercept the final prepared form, downstream of template expansion,
        # number parsing, overflow handling and every plugin retry.
        if request.method != "POST" or request.url != f"https://api.twilio.com/2010-04-01/Accounts/{SID}/Messages.json":
            raise AssertionError("Unexpected provider request")
        fields = parse_qs(request.body, keep_blank_values=True, strict_parsing=True)
        if set(fields) != {"To", "From", "Body"} or any(len(v) != 1 for v in fields.values()):
            raise AssertionError("Expected exactly one To, From and Body")
        message = {key.lower(): value[0] for key, value in fields.items()}
        messages.append(message)
        response = requests.Response()
        response.request = request
        response.url = request.url
        response.headers["Content-Type"] = "application/json"
        if message["to"] == "+12025550199":
            response.status_code = 429
            response.headers["Retry-After"] = "37"
            response._content = b'{"code":20429,"message":"Synthetic throttle"}'
        else:
            response.status_code = 201
            response._content = b'{"sid":"SMfixture","status":"queued"}'
        return response

    def observe(environ, start_response):
        nonlocal attempts
        path = environ["PATH_INFO"]
        if environ["REQUEST_METHOD"] == "GET" and path in ("/__sms", "/__attempts"):
            start_response("200 OK", [("Content-Type", "application/json")])
            return [json.dumps(messages if path == "/__sms" else attempts).encode()]
        if path.startswith("/notify"):
            attempts += 1
        return application(environ, start_response)

    with patch.object(requests.Session, "send", capture), make_server("0.0.0.0", 8000, observe) as server:
        server.serve_forever()


if __name__ == "__main__":
    if sys.argv[1:] == ["provision"]:
        provision()
    else:
        serve()
