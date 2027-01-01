import hashlib
import json
import runpy
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1] / "notifications"
release = runpy.run_path(str(ROOT / "release.py"))


class EvidenceTests(unittest.TestCase):
    def test_requires_matching_independent_evidence(self):
        with tempfile.TemporaryDirectory() as directory:
            record = Path(directory) / "release.json"
            base = json.loads((ROOT / "release.example.json").read_text())
            build = "a1" * 20
            route = "c4" * 8

            channel = "email"
            flows = {"email": "InquiryStatusChanged.Guest", "sms": "Direct.Twilio", "apns": "SelfTest.Apns",
                     "fcm": "SelfTest.Fcm", "webpush": "SelfTest.WebPush"}

            def validate(data):
                record.write_text(json.dumps(data))
                release["check"](record, build, route, channel, "v2", "b3" * 20, flows[channel], "qa")

            with self.assertRaises(ValueError):
                validate(base)
            for channel, specific in release["SPECIFIC"].items():
                proof = {}
                for key in release["COMMON"] | specific:
                    payload = ("Synthetic " + key).encode()
                    (record.parent / (key + ".txt")).write_bytes(payload)
                    proof[key] = hashlib.sha256(payload).hexdigest()
                result = dict(base, build=build, rollback_build="b3" * 20, channel=channel, flow=flows[channel],
                              route=route, revision="v2", recovery_owner="test", approved_account=True,
                              correct_destination=True, receipts=1, capacity_approved=True, latency_ms=15,
                              budget_ms=100, exceptions=[], evidence=proof, environment="qa",
                              negative_receipts=0, unauthorized_sends=0, leaks=0, expired=0, acknowledged_by="oncall",
                              acknowledgement_seconds=3, response_budget_seconds=10,
                              checks=dict.fromkeys(release["CHECKS"][channel], True))
                validate(result)
                for key in release["CHECKS"][channel]:
                    with self.assertRaises(ValueError):
                        validate(result | {"checks": result["checks"] | {key: 1}})
                wrong_channel = "SelfTest.Apns" if channel == "email" else "InquirySubmitted.Required"
                for invalid_flow in ("NotEnrolled", wrong_channel, "WelcomeSms"):
                    record.write_text(json.dumps(result | {"flow": invalid_flow}))
                    with self.assertRaises(ValueError):
                        release["check"](record, build, route, channel, "v2", "b3" * 20, invalid_flow, "qa")
                (record.parent / "inventory.txt").unlink()
                with self.assertRaises(ValueError):
                    validate(result)
                (record.parent / "inventory.txt").write_bytes(b"Synthetic inventory")
                validate(result)
                for change in [dict(flow="InquiryStatusChanged.Preference"), dict(revision="old"), dict(channel="other"), dict(rollback_build="c4" * 20),
                               dict(build="3c" * 20), dict(rollback_build=build), dict(receipts=2),
                               dict(receipts=True), dict(unauthorized_sends=1), dict(leaks=1),
                               dict(latency_ms=101), dict(approved_account=False), dict(exceptions=["hold"]),
                               dict(environment="prod"), dict(negative_receipts=1), dict(negative_receipts=False),
                               dict(acknowledged_by=""), dict(acknowledgement_seconds=11), dict(checks={}),
                               dict(correct_destination=False), dict(evidence={})]:
                    with self.assertRaises(ValueError):
                        validate(result | change)
                (record.parent / "receipt.txt").write_text("changed")
                with self.assertRaises(ValueError):
                    validate(result)

    def test_cli_requires_evidence_for_every_channel(self):
        flows = {"email": "InquiryStatusChanged.Guest", "sms": "Direct.Twilio", "apns": "SelfTest.Apns",
                 "fcm": "SelfTest.Fcm", "webpush": "SelfTest.WebPush"}
        for channel, flow in flows.items():
            with self.subTest(channel=channel), tempfile.TemporaryDirectory() as directory:
                path = Path(directory) / "release.json"
                command = [sys.executable, str(ROOT / "release.py"), str(path),
                           "--build", "ab" * 20, "--rollback-build", "cd" * 20, "--route", "ef" * 8,
                           "--environment", "qa", "--revision", "v2", "--channel", channel, "--flow", flow]
                subprocess.run([*command, "--prepare"], check=True, capture_output=True)
                blocked = path.read_bytes()
                record = json.loads(blocked)
                self.assertEqual(record["checks"], dict.fromkeys(release["CHECKS"][channel], False))
                for name in record["evidence"]:
                    (path.parent / (name + ".txt")).write_text("Synthetic " + name)
                hashes = subprocess.check_output([*command, "--hashes"])
                self.assertEqual(json.loads(hashes), release["digests"](path.parent, channel))
                result = subprocess.run(command, capture_output=True)
                self.assertNotEqual(result.returncode, 0)
                self.assertIn(b"Release blocked", result.stderr)
                self.assertEqual(path.read_bytes(), blocked)

    def test_preparation_never_overwrites_or_approves(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "release.json"
            selection = dict(build="ab"*20, rollback_build="cd"*20, route="ef"*8, channel="apns",
                             environment="staging", flow="SelfTest.Apns", revision="v2")
            release["prepare"](path, **selection)
            record = json.loads(path.read_text())
            self.assertEqual(path.stat().st_mode & 0o077, 0)
            self.assertEqual(set(record), release["FIELDS"])
            self.assertFalse(record["checks"]["physical_device"])
            self.assertIn("environment", record["evidence"])
            with self.assertRaises(ValueError):
                release["check"](path, **selection)
            with self.assertRaises(FileExistsError):
                release["prepare"](path, **selection)
            self.assertEqual(record, json.loads(path.read_text()))
