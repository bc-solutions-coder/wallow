"""Exercise a locked Apprise route against the dedicated Mailpit in test-apprise.sh."""

import os
import secrets
import sys
from email import policy
from email.parser import BytesParser

import apprise
import requests
from core.version import __version__ as api_version

API = "http://127.0.0.1:8000"
MAILPIT = "http://apprise-mailpit:8025/api/v1"
ROUTE = """
template:
  - recipient
urls:
  - mailto://apprise-mailpit:1025?from=notifications@example.org&retry=0:
      - tag: email
        to: ${RECIPIENT}
"""

http = requests.Session()
http.trust_env = False  # Never send fixture requests or credentials to a host proxy.


def check(condition, message):
    if not condition:
        raise SystemExit(message)


def api(path, login, payload=None, expected=200):
    method = "GET" if payload is None else "POST"
    response = http.request(
        method, API + path, auth=login, headers={"Accept": "application/json"},
        json=payload, timeout=(10, 60), allow_redirects=False,
    )
    check(response.status_code == expected,
          f"{method} {path} expected HTTP {expected}, got {response.status_code}")
    if expected == 200:
        return response.json()


def provision(key="wallowtest", route_yaml=ROUTE, login=None):
    admin = (os.environ["APPRISE_USER"], os.environ["APPRISE_PASSWORD"])
    sender = login or ("wallow", os.environ["APPRISE_TEST_SENDER_PASSWORD"])
    status = api("/status", admin)
    check(status["stateful_enabled"] and not status["stateless_enabled"],
          "Expected saved routes only")
    api("/notify", admin, {"body": "stateless disabled"}, 403)
    route = {"format": "yaml", "config": route_yaml}
    api(f"/add/{key}", admin, route)
    api(f"/auth/{key}", admin, {
        "access": "locked", "username": sender[0], "password": sender[1],
    })
    check(api(f"/auth/{key}", admin)["access"] == "locked", "Expected locked login")
    # Exercise the actual permission boundary rather than inferring it from a health flag.
    api(f"/json/urls/{key}", sender, expected=403)
    api(f"/add/{key}", sender, route, expected=403)
    saved = api(f"/json/urls/{key}", admin)
    check(len(saved["urls"]) == 1 and saved["tags"] == ["email"],
          "Expected one saved email route")
    print("Locked sender cannot read or replace the saved configuration")
    return sender


def mailbox():
    response = http.get(MAILPIT + "/messages", timeout=5)
    response.raise_for_status()
    page = response.json()
    check(page["total"] == len(page["messages"]), "Unexpected extra mail")
    return {item["ID"]: item["Subject"] for item in page["messages"]}


def verify_message(message_id, recipient, subject, body):
    response = http.get(f"{MAILPIT}/message/{message_id}/raw", timeout=5)
    response.raise_for_status()
    message = BytesParser(policy=policy.default).parsebytes(response.content)
    # Mailpit writes the first SMTP RCPT TO in Received. The fixture limits RCPT TO to one.
    check(f"for <{recipient}>;" in message["Received"], "Wrong envelope recipient")
    check(message["Return-Path"] == "<notifications@example.org>", "Wrong envelope sender")
    check([a.addr_spec for a in message["From"].addresses] == ["notifications@example.org"],
          "Wrong From header")
    check([a.addr_spec for a in message["To"].addresses] == [recipient], "Wrong To header")
    check("Cc" not in message and "Bcc" not in message, "Unexpected copy recipient")
    check(message["Subject"] == subject, "Wrong subject")
    html = message.get_body(("html",))
    check(html and html.get_content().strip() == body, "Wrong HTML body")


def main():
    print(f"Apprise API {api_version}, core {apprise.__version__}", flush=True)
    check(api_version == apprise.__version__ == "2.5.0", "Unexpected Apprise versions")
    sender = provision()
    if len(sys.argv) > 1 and sys.argv[1] == "managed":
        if "APPRISE_ROTATION_PASSWORD" in os.environ:
            provision("wallowv2", ROUTE.replace("notifications@example.org", "next@example.org"),
                      ("next", os.environ["APPRISE_ROTATION_PASSWORD"]))
        provision("wallowreports", ROUTE.replace("notifications@example.org", "reports@example.org"))
    known = {}
    check(mailbox() == known, "Expected a fresh Mailpit instance")
    for recipient in ("Guest+case@example.org", "Another.User@example.net"):
        marker = secrets.token_hex(8)
        payload = {
            "tag": "email", "template": {"recipient": recipient},
            "title": f"Inquiry reviewed {marker}", "format": "html",
            "body": f"<p>Inquiry {marker} is now Reviewed.</p>",
        }
        api("/notify/wallowtest", sender, payload)
        messages = mailbox()
        new_ids = messages.keys() - known.keys()
        check(len(new_ids) == 1, "Expected one new message")
        message_id = new_ids.pop()
        known[message_id] = payload["title"]
        check(messages == known, "Unexpected message or missing marker")
        verify_message(message_id, recipient, payload["title"], payload["body"])
    print("Two dynamic recipients verified at SMTP delivery")

    api("/notify/unknown", sender, payload, 401)
    check(mailbox() == known, "Unexpected mail for unknown configuration")
    print("Rejected unknown configuration with no extra mail")

    for name, login, data, expected in (
        ("missing recipient", sender, {**payload, "template": {}}, 424),
        ("incorrect login", ("wallow", secrets.token_hex(16)), payload, 401),
        ("unknown tag", sender, {**payload, "tag": "unknown"}, 424),
        ("all tags", sender, {**payload, "tag": "all"}, 400),
        ("no tag", sender, {k: v for k, v in payload.items() if k != "tag"}, 400),
    ):
        api("/notify/wallowtest", login, data, expected)
        check(mailbox() == known, f"Unexpected mail after {name}")
        print(f"Rejected {name} with HTTP {expected} and no extra mail")


if __name__ == "__main__":
    main()
