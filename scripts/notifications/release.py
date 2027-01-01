#!/usr/bin/env python3
"""Offline review of one controlled route. Never opens a network connection or prints evidence."""
import argparse
import csv
import hashlib
import json
import os
import re
from pathlib import Path

COMMON = {"inventory", "receipt", "revocation", "failure", "restore", "compatibility", "alert", "privacy", "continuity", "limits", "isolation", "boundary"}
SPECIFIC = {
    "email": {"authentication", "bounce"},
    "sms": {"consent", "segments"},
    "fcm": {"device", "project"},
    "apns": {"device", "environment"},
    "webpush": {"device", "signer"},
}
NATIVE = {"foreground", "background", "offline", "token_refresh", "account_switch",
          "rejected_token", "credential_rotation", "physical_device"}
CHECKS = {
    "email": {"sender_authenticated", "bounce_observed"},
    "sms": {"verified_consent", "stop_honored", "segments_verified"},
    "fcm": NATIVE | {"project_match", "oauth_refresh"},
    "apns": NATIVE | {"bundle_match", "environment_match", "provider_authentication"},
    "webpush": {"signer_match", "closed_tab", "offline_over_60s", "same_origin_click", "unsubscribe"},
}
FIELDS = {
    "environment", "negative_receipts", "checks", "acknowledged_by", "acknowledgement_seconds", "response_budget_seconds",
    "build", "rollback_build", "channel", "flow", "revision", "route", "recovery_owner",
    "approved_account", "correct_destination", "receipts", "unauthorized_sends", "leaks",
    "latency_ms", "budget_ms", "expired", "capacity_approved", "exceptions", "evidence"
}


def distinct(items):
    result = dict(items)
    if len(result) != len(items):
        raise ValueError("duplicate field")
    return result


def identity(build, route, channel, revision, rollback_build, flow, environment):
    for sha in (build, rollback_build):
        if not re.fullmatch("[0-9a-f]{40}", sha) or len(set(sha)) == 1:
            raise ValueError("missing build")
    if build == rollback_build or not re.fullmatch("[0-9a-f]{16}", route):
        raise ValueError("wrong release")
    for label in (revision, environment):
        if not re.fullmatch("[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}", label):
            raise ValueError("missing release identifier")
    with Path(__file__).with_name("flows.csv").open(encoding="utf-8", newline="") as register:
        matches = [row for row in csv.DictReader(register) if row["flow"] == flow]
    if (len(matches) != 1 or matches[0]["channel"] != channel or channel not in SPECIFIC
            or matches[0]["decision"] not in {"verified", "retained direct", "blocked"}):
        raise ValueError("inactive or ambiguous flow")
    return dict(build=build, rollback_build=rollback_build, channel=channel, flow=flow,
                environment=environment, route=route, revision=revision)


def prepare(path, **selection):
    record = json.loads(Path(__file__).with_name("release.example.json").read_text(), object_pairs_hook=distinct)
    channel = selection["channel"]
    record.update(identity(**selection))
    record["checks"] = dict.fromkeys(sorted(CHECKS[channel]), False)
    record["evidence"] = dict.fromkeys(sorted(COMMON | SPECIFIC[channel]), "")
    # The directory already holds the restricted inventory. Never replace an earlier assessment.
    with os.fdopen(os.open(path, os.O_CREAT | os.O_WRONLY | os.O_EXCL, 0o600), "w", encoding="utf-8") as output:
        json.dump(record, output, indent=2)
        output.write("\n")


def digests(directory, channel):
    hashes = {}
    seen = set()
    for name in sorted(COMMON | SPECIFIC[channel]):
        artifact = directory / (name + ".txt")
        if not artifact.is_file() or artifact.is_symlink() or not 0 < artifact.stat().st_size <= 1048576:
            raise ValueError("missing evidence")
        payload = artifact.read_bytes()
        if not payload.strip():
            raise ValueError("empty evidence")
        digest = hashlib.sha256(payload).hexdigest()
        if digest in seen:
            raise ValueError("duplicate evidence")
        seen.add(digest)
        hashes[name] = digest
    return hashes


def check(path, build, route, channel, revision, rollback_build, flow, environment):
    expected = identity(build, route, channel, revision, rollback_build, flow, environment)
    if path.is_symlink() or not path.is_file() or path.stat().st_size > 65536:
        raise ValueError("invalid record")
    data = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=distinct)
    if not isinstance(data, dict) or set(data) != FIELDS or any(data[k] != v for k, v in expected.items()):
        raise ValueError("unexpected release or fields")
    for field in ("recovery_owner", "acknowledged_by"):
        if not re.fullmatch("[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}", data[field]):
            raise ValueError("missing owner")
    checks = data["checks"]
    if not isinstance(checks, dict) or set(checks) != CHECKS[channel] or any(v is not True for v in checks.values()):
        raise ValueError("incomplete provider checks")
    if any(data[key] is not True for key in ("approved_account", "correct_destination", "capacity_approved")):
        raise ValueError("unapproved")
    for field in ("latency_ms", "budget_ms", "negative_receipts", "acknowledgement_seconds", "response_budget_seconds", "receipts", "unauthorized_sends", "leaks", "expired"):
        if type(data[field]) is not int or data[field] < 0:
            raise ValueError("invalid count")
    if (data["negative_receipts"] or not 0 < data["acknowledgement_seconds"] <= data["response_budget_seconds"]
            or data["receipts"] != 1 or data["unauthorized_sends"] or data["leaks"] or data["expired"]
            or data["exceptions"] != [] or not 0 < data["latency_ms"] <= data["budget_ms"]):
        raise ValueError("unsafe result")
    if data["evidence"] != digests(path.parent, channel):
        raise ValueError("incorrect evidence")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("record", type=Path)
    action = parser.add_mutually_exclusive_group()
    action.add_argument("--prepare", action="store_true", help="create a fresh blocked record")
    action.add_argument("--hashes", action="store_true", help="print evidence hashes for review without changing files")
    parser.add_argument("--environment", required=True)
    parser.add_argument("--build", required=True)
    parser.add_argument("--route", required=True)
    parser.add_argument("--rollback-build", required=True)
    parser.add_argument("--channel", required=True)
    parser.add_argument("--flow", required=True)
    parser.add_argument("--revision", required=True)
    args = parser.parse_args()
    try:
        selection = identity(args.build, args.route, args.channel, args.revision, args.rollback_build, args.flow, args.environment)
        if args.prepare:
            prepare(args.record, **selection)
            print("Blocked record created. Supply controlled results and independent evidence.")
        elif args.hashes:
            print(json.dumps(digests(args.record.parent, args.channel), indent=2))
        else:
            check(args.record, **selection)
            print("Evidence integrity verified. Recovery owner must review the contents and approve release.")
    except (OSError, csv.Error, KeyError, TypeError, ValueError, RecursionError):
        raise SystemExit("Release blocked. Review the record and restricted evidence directory.") from None
