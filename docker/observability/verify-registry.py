#!/usr/bin/env python3
"""Exercise the same private rotation, revocation and tombstone before and after a cold copy."""
import datetime
import hashlib
import json
import os
import sys
import urllib.error
import urllib.request
import uuid

root = uuid.UUID(os.environ["RESTORE_FIXTURE"])
seed = sys.argv[1] == "seed"
if not seed and sys.argv[1] != "verify":
    raise SystemExit("Choose seed or verify")
management = os.environ["GATEWAY_MANAGEMENT_SECRET"]


def call(url, method, token, payload, expected=200):
    req = urllib.request.Request(url, json.dumps(payload).encode(), method=method, headers={
        "Authorization": "Bearer " + token, "Content-Type": "application/json",
        "X-Wallow-Environment": "test", "X-Wallow-Release": "restore-1"})
    try:
        with urllib.request.urlopen(req, timeout=8) as response:
            assert response.status == expected, response.status
            data = response.read()
            return json.loads(data) if data else None
    except urllib.error.HTTPError as error:
        if error.code != expected:
            raise


def verify_case(state):
    reg = str(uuid.uuid5(root, state))
    path = "http://gateway:8081/control/v1/registrations/" + reg
    app = "restore-" + reg
    keys = [str(uuid.uuid5(root, state + name)) for name in ("old", "new")]
    secrets = [os.environ["RESTORE_OLD"], os.environ["RESTORE_NEW"]]
    credentials = [dict(id=key, verifier=hashlib.sha256(value.encode()).hexdigest())
                   for key, value in zip(keys, secrets)]
    initial = dict(revision=1, clientId=app, applicationId=app, serverService=app + "-server",
                   browserService=app + "-browser", environments=["test"], state="Enabled",
                   credentials=credentials[:1], rotation=None)
    if seed:
        call(path, "PUT", management, initial)
    else:
        call(path, "PUT", management, initial, 409)
    active = state == "Enabled"
    rotation = dict(operationId=str(uuid.uuid5(root, "rotation")), previousCredentialId=keys[0],
                    newCredentialId=keys[1])
    revision = dict(initial, revision=2, state=state, credentials=credentials if active else [],
                    rotation=rotation if active else None)
    before = datetime.datetime.now(datetime.UTC)
    ack = call(path, "PUT", management, revision)
    after = datetime.datetime.now(datetime.UTC)
    assert ack["Revision"] == 2 and ack["RegistrationId"] == reg
    if active:
        deadline = datetime.datetime.fromisoformat(ack["PreviousCredentialExpiresAt"])
        start = datetime.datetime.fromisoformat(ack["AcknowledgedAt"])
        # The deadline is stored at millisecond precision before the acknowledgement.
        # Replay must return the original acknowledgement rather than extend its lifetime.
        if seed:
            rotation_time = deadline - datetime.timedelta(hours=24)
            assert before - datetime.timedelta(milliseconds=1) <= rotation_time <= start <= after
    elif state == "Deleted":
        call(path, "PUT", management, dict(initial, revision=3), 409)
    for key, value in zip(keys, secrets):
        call("http://gateway:8080/v1/logs", "POST", key + "." + value, {}, 200 if active else 401)
    return ack


print(json.dumps([verify_case(state) for state in ("Enabled", "Disabled", "Deleted")], sort_keys=True))
