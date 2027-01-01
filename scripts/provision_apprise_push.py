"""Provision one immutable native-push revision on every private Apprise replica.

Run with Python 3.11+, requests and cryptography. Serialize administrator changes. Disable the
revision in Wallow before revocation. See scripts/provision_apprise_push.md.
"""

import argparse
import hashlib
import json
import os
import re
import sys
from pathlib import Path
from uuid import UUID

import requests
from cryptography.exceptions import UnsupportedAlgorithm
from cryptography.hazmat.primitives.asymmetric.rsa import RSAPrivateKey
from cryptography.hazmat.primitives.serialization import load_pem_private_key

NAME = r"[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}"
DOMAIN = r"[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*"
OAUTH = "https://oauth2.googleapis.com/token"
KEYS = Path("/run/secrets")


class ReplicaFailure(ValueError):
    """One or more replicas could not be reconciled."""


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_fields(pairs):
    result = dict(pairs)
    require(len(result) == len(pairs), "Duplicate JSON field")
    return result


def plan(profile):
    """Derive only non-secret fields. Match ApprisePushAdapter.ConfigurationId."""
    tenant = UUID(profile["TenantId"])
    platform = profile["Platform"]
    require(tenant.int > 1 and platform in ("Fcm", "Apns"), "Expected a tenant and native platform")
    require(all(re.fullmatch(NAME, profile[k]) for k in ("Profile", "Revision")), "Invalid profile or revision")
    fields = {"TenantId", "Platform", "Profile", "Revision", "Replicas"}
    if platform == "Fcm":
        fields.add("ProjectId")
        require(re.fullmatch(r"[a-z][a-z0-9-]{4,28}[a-z0-9]", profile["ProjectId"]), "Invalid project ID")
    else:
        fields.update(("BundleId", "Environment", "GorushDomain"))
        require(len(profile["BundleId"]) <= 255 and
                re.fullmatch(r"[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+", profile["BundleId"]), "Invalid bundle ID")
        require(profile["Environment"] in ("sandbox", "production") and
                re.fullmatch(DOMAIN, profile["GorushDomain"]), "Invalid Apple environment or Gorush domain")
    require(set(profile) == fields, "Unexpected or missing profile fields")
    origins = profile["Replicas"]
    require(isinstance(origins, list) and origins and len(set(origins)) == len(origins)
            and all(re.fullmatch(rf"https://{DOMAIN}(?::[1-9][0-9]{{0,4}})?", origin) for origin in origins),
            "Expected a list of unique HTTPS replica origins")
    tag = platform.lower()
    identity = "\n".join((tenant.hex, tag, profile["Profile"], profile["Revision"],
                          profile.get("ProjectId", ""), profile.get("BundleId", ""), profile.get("Environment", "")))
    key = "wp" + hashlib.sha256(identity.encode()).hexdigest()[:40]
    return {**{k: v for k, v in profile.items() if k not in ("Replicas", "GorushDomain")},
            "TenantId": str(tenant), "Tag": tag, "ConfigurationKey": key, "Username": key}


def route_yaml(profile, key, keys):
    if profile["Platform"] == "Fcm":
        path = keys / (key + ".json")
        require(path.stat().st_size <= 5000, "Service account exceeds gateway limit")
        account = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique_fields)
        require(account["type"] == "service_account" and account["project_id"] == profile["ProjectId"]
                and account.get("token_uri", OAUTH) == OAUTH and account["private_key_id"]
                and account["client_email"] and account["private_key"].startswith("-----BEGIN PRIVATE KEY-----"),
                "Wrong Firebase service account")
        private_key = load_pem_private_key(account["private_key"].encode(), password=None)
        require(isinstance(private_key, RSAPrivateKey) and private_key.key_size >= 2048, "Expected RSA signing key")
        url = f'fcm://{profile["ProjectId"]}?mode=oauth2&keyfile={path}'
    else:
        user = os.environ["APPRISE_GORUSH_USER"]
        password = os.environ["APPRISE_GORUSH_PASSWORD"]
        require(password not in (os.environ["APPRISE_PASSWORD"], os.environ["APPRISE_PUSH_PASSWORD"])
                and re.fullmatch(NAME, user) and re.fullmatch(r"[A-Za-z0-9_-]{32,255}", password),
                "Expected URL-safe Gorush credentials")
        host = f'gorush-{profile["Environment"]}.{profile["GorushDomain"]}'
        url = f'gorushs://{user}:{password}@{host}?platform=ios&topic={profile["BundleId"]}'
    return f"""template:
  - token
urls:
  - {url}&retry=0&overflow=upstream&redirect=no:
      - tag: {profile['Platform'].lower()}
        to: ${{TOKEN}}
"""


def reconcile(session, origin, admin, sender, route, yaml, operation):
    key = route["ConfigurationKey"]

    def api(path, payload=None, *, login=admin, expected=(200,)):
        session.cookies.clear()  # Never reuse administrator cookies for sender checks.
        response = session.request("GET" if payload is None else "POST", origin + path,
                                   json=payload, auth=login, headers={"Accept": "application/json"},
                                   timeout=(5, 15), allow_redirects=False)
        require(response.status_code in expected, "Unexpected HTTP status")
        if response.status_code == 200:
            content = response.json(object_pairs_hook=unique_fields)
            # Only a 204 can mean that the revision is available for creation.
            require(isinstance(content, dict), "Invalid gateway response")
            return content

    def saved():
        return api("/get/" + key, {}, expected=(200, 204))

    if operation == "revoke":
        # /del also removes the associated per-configuration login.
        api("/del/" + key, {}, expected=(204,))
        require(saved() is None and not api("/auth/" + key)["username"], "Incomplete revocation")
        return

    status = api("/status")
    require(status["privilege"] == "admin" and status["stateful_enabled"] and not status["stateless_enabled"]
            and status["attach_lock"] and "reminders_enabled" not in status, "Unsafe Apprise settings")
    config = saved()
    if config is None and operation == "provision":
        require(not api("/auth/" + key)["username"], "Unexpected existing credentials")
        api("/add/" + key, {"format": "yaml", "config": yaml})
        api("/auth/" + key, {"username": key, "password": sender[1], "access": "locked"})
        config = saved()
    require(config and config["format"] == "yaml" and config["config"].rstrip() == yaml.rstrip(),
            "Missing or mismatched gateway route")
    for login in (admin, sender):
        auth = api("/auth/" + key, login=login)
        require(auth["username"] == key and auth["access"] == "locked", "Incorrect access policy")
    api("/json/urls/" + key, login=sender, expected=(403,))
    urls = api("/json/urls/" + key)
    require(len(urls["urls"]) == 1 and urls["tags"] == [route["Tag"]], "Incorrect route count or tag")
    verify_entry(urls["urls"][0])


def verify_entry(entry):
    # Pinned 2.5.0 returns the literal string "0" for a pending URL template.
    retry = entry["retry"]
    require(entry["template"] == {"token": None} and (retry == "0" or (type(retry) is int and retry == 0))
            and entry["enabled"] is True and entry["optional"] is False,
            "Ineffective token template, enabled state or retry policy")


def apply(operation, profile, *, keys=KEYS):
    route = plan(profile)
    if operation == "plan":
        return route
    require(operation in ("provision", "check", "revoke"), "Unknown operation")
    admin = (os.environ["APPRISE_USER"], os.environ["APPRISE_PASSWORD"])
    sender = yaml = None
    if operation != "revoke":
        sender = (route["Username"], os.environ["APPRISE_PUSH_PASSWORD"])
        require(sender[0] != admin[0] and sender[1] != admin[1] and re.fullmatch(r"[A-Za-z0-9_-]{32,255}", sender[1]),
                "Expected dedicated sender credentials")
        yaml = route_yaml(profile, sender[0], keys)
    failed = []
    for index, origin in enumerate(profile["Replicas"], start=1):
        try:
            with requests.Session() as session:
                session.trust_env = False
                reconcile(session, origin, admin, sender, route, yaml, operation)
        except (OSError, ValueError, TypeError, KeyError, requests.RequestException):
            # Keep going, especially for revocation. Never print a provider
            # response, URL or exception that may include credentials.
            failed.append(index)
    if failed:
        raise ReplicaFailure(f"Failed on replica positions {failed}. Keep disabled and reconcile before activation.")
    return route


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("operation", choices=["plan", "provision", "check", "revoke"])
    parser.add_argument("profile", type=Path)
    args = parser.parse_args()
    try:
        profile = json.loads(args.profile.read_text(encoding="utf-8"), object_pairs_hook=unique_fields)
        print(json.dumps(apply(args.operation, profile), indent=2))
    except ReplicaFailure as error:
        sys.exit(str(error))
    except (OSError, ValueError, TypeError, KeyError, AttributeError, UnsupportedAlgorithm):
        sys.exit("Invalid push profile, credentials or key material. Keep disabled.")


if __name__ == "__main__":
    main()
