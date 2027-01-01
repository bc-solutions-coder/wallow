import hashlib
import json
import runpy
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
                release["check"](record, build, route, channel, "v2", "b3" * 20, flows[channel])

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
                              budget_ms=100, exceptions=[], evidence=proof)
                validate(result)
                wrong_channel = "SelfTest.Apns" if channel == "email" else "InquirySubmitted.Required"
                for invalid_flow in ("NotEnrolled", wrong_channel, "WelcomeSms"):
                    record.write_text(json.dumps(result | {"flow": invalid_flow}))
                    with self.assertRaises(ValueError):
                        release["check"](record, build, route, channel, "v2", "b3" * 20, invalid_flow)
                (record.parent / "inventory.txt").unlink()
                with self.assertRaises(ValueError):
                    validate(result)
                (record.parent / "inventory.txt").write_bytes(b"Synthetic inventory")
                for change in [dict(flow="InquiryStatusChanged.Preference"), dict(revision="old"), dict(channel="other"), dict(rollback_build="c4" * 20),
                               dict(build="3c" * 20), dict(rollback_build=build), dict(receipts=2),
                               dict(receipts=True), dict(unauthorized_sends=1), dict(leaks=1),
                               dict(latency_ms=101), dict(approved_account=False), dict(exceptions=["hold"]),
                               dict(correct_destination=False), dict(evidence={})]:
                    with self.assertRaises(ValueError):
                        validate(result | change)
                (record.parent / "receipt.txt").write_text("changed")
                with self.assertRaises(ValueError):
                    validate(result)
