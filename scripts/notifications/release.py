#!/usr/bin/env python3
"""Offline review of one controlled route. Never opens a network connection or prints evidence."""
import argparse
import csv
import hashlib
import json
import re
from pathlib import Path

COMMON = {"inventory", "receipt", "revocation", "failure", "restore", "compatibility", "alert", "privacy", "continuity"}
SPECIFIC = {
    "email": {"authentication", "bounce"},
    "sms": {"consent", "segments"},
    "fcm": {"device", "project"},
    "apns": {"device", "environment"},
    "webpush": {"device", "signer"},
}
FIELDS = {
    "build", "rollback_build", "channel", "flow", "revision", "route", "recovery_owner",
    "approved_account", "correct_destination", "receipts", "unauthorized_sends", "leaks",
    "latency_ms", "budget_ms", "expired", "capacity_approved", "exceptions", "evidence"
}


def distinct(items):
    result = dict(items)
    if len(result) != len(items):
        raise ValueError("duplicate field")
    return result


def check(path, build, route, channel, revision, rollback_build, flow):
    data = json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=distinct)
    if not isinstance(data, dict) or set(data) != FIELDS:
        raise ValueError("unexpected fields")
    for field in ("build", "rollback_build"):
        if not re.fullmatch("[0-9a-f]{40}", data[field]) or len(set(data[field])) == 1:
            raise ValueError("missing build")
    if (data["channel"], data["revision"], data["rollback_build"]) != (channel, revision, rollback_build):
        raise ValueError("unexpected release")
    # Several business flows can share a gateway account and revision.
    with Path(__file__).with_name("flows.csv").open(encoding="utf-8", newline="") as register:
        matches = [row for row in csv.DictReader(register) if row["flow"] == flow]
    if data["flow"] != flow or len(matches) != 1 or matches[0]["channel"] != channel:
        raise ValueError("wrong or ambiguous flow")
    if matches[0]["decision"] not in {"verified", "retained direct", "blocked"}:
        raise ValueError("inactive flow")
    if data["build"] != build or build == data["rollback_build"]:
        raise ValueError("wrong build")
    if data["route"] != route or not re.fullmatch("[0-9a-f]{16}", route):
        raise ValueError("wrong route")
    for field in ("revision", "recovery_owner"):
        if not re.fullmatch("[a-zA-Z0-9_-][a-zA-Z0-9_.-]{0,99}", data[field]):
            raise ValueError("missing owner or revision")
    if any(data[key] is not True for key in ("approved_account", "correct_destination", "capacity_approved")):
        raise ValueError("unapproved")
    for field in ("latency_ms", "budget_ms", "receipts", "unauthorized_sends", "leaks", "expired"):
        if type(data[field]) is not int or data[field] < 0:
            raise ValueError("invalid count")
    if (data["receipts"] != 1 or data["unauthorized_sends"] or data["leaks"] or data["expired"]
            or data["exceptions"] != [] or not 0 < data["latency_ms"] <= data["budget_ms"]):
        raise ValueError("unsafe result")
    expected = COMMON | SPECIFIC[data["channel"]]
    if not isinstance(data["evidence"], dict) or set(data["evidence"]) != expected:
        raise ValueError("incomplete evidence")
    seen = set()
    for name, digest in data["evidence"].items():
        artifact = path.parent / (name + ".txt")
        if not artifact.is_file() or artifact.is_symlink() or not 0 < artifact.stat().st_size <= 1048576:
            raise ValueError("missing evidence")
        if digest in seen or hashlib.sha256(artifact.read_bytes()).hexdigest() != digest:
            raise ValueError("incorrect evidence")
        seen.add(digest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("record", type=Path)
    parser.add_argument("--build", required=True)
    parser.add_argument("--route", required=True)
    parser.add_argument("--rollback-build", required=True)
    parser.add_argument("--channel", required=True)
    parser.add_argument("--flow", required=True)
    parser.add_argument("--revision", required=True)
    args = parser.parse_args()
    try:
        check(args.record, args.build, args.route, args.channel, args.revision, args.rollback_build, args.flow)
    except (OSError, csv.Error, KeyError, TypeError, ValueError, RecursionError):
        raise SystemExit("Release blocked. Review the record and restricted evidence directory.") from None
    print("Evidence integrity verified. Recovery owner must review the contents and approve release.")
