"""Keep handoff decisions aligned with the actual handlers, public contracts and installation."""
import csv
from datetime import date
import json
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[2]
MODULE = ROOT / "api/src/Modules/Notifications/Wallow.Notifications"
OPS = ROOT / "scripts/notifications"


class HandoffTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with (OPS / "flows.csv").open(encoding="utf-8", newline="") as register:
            cls.rows = list(csv.DictReader(register))

    def test_each_decision_is_traceable(self):
        self.assertEqual(len(self.rows), len({row["flow"] for row in self.rows}))
        for row in self.rows:
            with self.subTest(flow=row["flow"]):
                self.assertTrue(all(value and value.strip() for value in row.values()))
                self.assertIn(row["decision"], {"verified", "blocked", "deliberately disabled", "retained direct"})
                date.fromisoformat(row["decision_date"])
                self.assertTrue((ROOT / row["evidence"]).is_file())
        welcome, = (r for r in self.rows if r["source"] == "UserRegisteredEvent")
        self.assertEqual(welcome["decision"], "deliberately disabled")

    def test_all_event_receivers_and_platforms_are_accounted_for(self):
        sources = {r["source"] for r in self.rows}
        handlers = MODULE / "EventHandlers"
        events = set()
        local = set()
        for path in handlers.glob("*Handler.cs"):
            if path.stem.endswith("NotificationHandler"):
                event, = re.findall(r"\b(\w+Event)\s+message\b", path.read_text())
                events.add(event)
            else:
                local.add(path.stem)
        self.assertEqual(events, {s for s in sources if s.endswith("Event")})
        self.assertEqual(local | {"SseNotificationService"}, {r["source"] for r in self.rows if r["channel"] in ("sse", "inbox")})
        enum = (MODULE / "Domain/Channels/Push/Enums/PushPlatform.cs").read_text()
        platforms = set(re.findall(r"^\s+(\w+)\s*=", enum, re.M))
        self.assertEqual({"SelfTest." + name for name in platforms},
                         {r["flow"] for r in self.rows if r["source"] == "SendPushCommand"})
        contract = (ROOT / "api/src/Shared/Wallow.Shared.Contracts/Notifications/Email/IEmailService.cs").read_text()
        self.assertEqual(set(re.findall(r"Task (\w+)\(", contract)),
                         {r["source"] for r in self.rows if r["flow"].startswith("SharedEmail.")})
        self.assertEqual({"Direct.Smtp", "Direct.Twilio"} | {"Direct." + name for name in platforms},
                         {r["flow"] for r in self.rows if r["flow"].startswith("Direct.")})

    def test_example_covers_each_email_audience(self):
        email = json.loads((OPS / "routes.example.json").read_text())["ManagedEmail"]
        expected = [(row["flow"], row["profile"], row["source"]) for row in self.rows
                    if row["channel"] == "email" and row["source"].endswith("Event")]
        actual = []
        for key, scope in (("Routes", "tenant"), ("PlatformRoutes", "platform")):
            for route in email[key]:
                purpose, policy = route["Purpose"], route["Policy"]
                expected_type = "InquiryComment" if purpose == "InquiryCommentAdded" else purpose
                self.assertEqual(route.get("NotificationType"), expected_type if policy == "Preference" else None)
                if purpose == "SharedEmail":
                    self.assertEqual((scope, route["SenderProfile"], policy), ("tenant", "default", "Required"))
                else:
                    actual.append((purpose + "." + policy, "/".join([scope, route["SenderProfile"], policy]),
                                   purpose + "Event"))
        self.assertCountEqual(actual, expected)
        self.assertEqual(sum(route["Purpose"] == "SharedEmail" for route in email["Routes"]), 1)
        self.assertFalse(email["DispatchEnabled"])

    def test_apprise_upgrade_moves_production_and_contract_pins_together(self):
        pins = []
        for path in ("docker/docker-compose.apprise.yml", "docker/docker-compose.notification-gateway.yml",
                     "scripts/test-notification-boundary.sh"):
            pin, = re.findall(r"caronc/apprise:([\d.]+@sha256:[0-9a-f]{64})\b", (ROOT / path).read_text())
            pins.append(pin)
        self.assertEqual(len(set(pins)), 1)
        version = pins[0].split("@")[0]
        for path in ("gateway/gateway.py", "ci/apprise_smoke.py", "ci/apprise_sms.py", "ci/apprise_push.py"):
            self.assertIn(f'api_version == apprise.__version__ == "{version}"', (ROOT / "scripts" / path).read_text())
