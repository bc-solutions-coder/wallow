"""Offline tests for the single-send ZeptoMail fixture. Never use provider credentials."""
import argparse
import asyncio
import importlib.util
import json
import subprocess
import sys
import tempfile
import unittest
from email.message import EmailMessage
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]


def load(path):
    spec = importlib.util.spec_from_file_location(path.stem, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


pilot = load(ROOT / "scripts/test-zeptomail.py")
relay = load(ROOT / "docker/zeptomail-relay/relay.py")
CONFIG = dict(agent="sandbox", sender="sender@example.org", recipient="guest+pilot@example.org",
              smtp_host="smtp.zeptomail.com", smtp_password="synthetic.fake+smtp=credential")
ID = "85b97050-7d80-4097-a52d-05c0861675ff"


class PilotTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.folder = Path(directory.name)
        self.path = self.folder / "private.json"
        pilot.initialize(self.path)

    def test_init_is_exclusive_and_check_never_prints_secrets(self):
        self.assertFalse(self.path.stat().st_mode & 0o077)
        with self.assertRaises(ValueError):
            pilot.read_config(self.path)
        self.path.write_text(json.dumps(CONFIG))
        with self.assertRaises(FileExistsError):
            pilot.initialize(self.path)
        command = [sys.executable, pilot.__file__, "check", "--secrets", self.path]
        result = subprocess.run(command, capture_output=True, check=True)
        self.assertNotIn(CONFIG["smtp_password"].encode(), result.stdout + result.stderr)
        self.path.chmod(0o644)
        with self.assertRaises(ValueError):
            pilot.read_config(self.path)

    def test_explicit_consent_and_agent_match(self):
        self.path.write_text(json.dumps(CONFIG))
        args = argparse.Namespace(action="offline", confirm_send=False, secrets=pilot.DEFAULT)
        with patch.object(pilot, "read_config", side_effect=AssertionError):
            self.assertEqual(pilot.selection(args)["agent"], "offline")
        args.secrets = self.path
        for action, confirmed in (("offline", False), ("sandbox", False), ("live", True)):
            args.action, args.confirm_send = action, confirmed
            with self.assertRaises(ValueError):
                pilot.selection(args)
        args.action = "sandbox"
        self.assertEqual(pilot.selection(args), CONFIG)

    def test_rejects_host_override_lists_and_duplicate_fields(self):
        for key, value in [("smtp_host", "smtp.zeptomail.com.example.org"), ("smtp_host", "127.0.0.1"),
                           ("recipient", "one@example.org,two@example.org"), ("recipient", CONFIG["sender"]),
                           ("sender", "sender@example.org\r\nBcc:someone@example.org"), ("smtp_password", "")]:
            self.path.write_text(json.dumps(CONFIG | {key: value}))
            with self.assertRaises(ValueError):
                pilot.read_config(self.path)
        self.path.write_text('{"agent":"live",' + json.dumps(CONFIG)[1:])
        with self.assertRaises(ValueError):
            pilot.read_config(self.path)

    def test_only_the_online_relay_has_egress(self):
        model = {
            "networks": {key: {"internal": key != "provider"}
                         for key in ("wallow-test", "provider", "delivery", "sender")},
            "services": {
                "postgres": {"networks": ["wallow-test"]},
                "valkey": {"networks": ["wallow-test"]},
                "mailpit": {"networks": ["wallow-test"]},
                "journey": {"networks": ["wallow-test", "sender"]},
                "notification-gateway": {"networks": ["sender", "delivery"]},
                "relay": {"networks": ["delivery", "provider"]},
            },
        }
        pilot.check_isolation(model, False)
        with self.assertRaises(ValueError):
            pilot.check_isolation(model, True)
        with patch.dict(model["services"]["journey"], ports=[{"published": "80"}]), self.assertRaises(ValueError):
            pilot.check_isolation(model, False)
        model["services"]["notification-gateway"]["networks"].append("provider")
        with self.assertRaises(ValueError):
            pilot.check_isolation(model, False)

    def test_wrong_recipient_copies_or_subject_never_reach_smtp(self):
        for change in ("envelope", "copy", "subject"):
            with self.subTest(change=change):
                message, envelope = self.prepare()
                if change == "envelope":
                    envelope.rcpt_tos.append("extra@example.org")
                if change == "copy":
                    message["Cc"] = "extra@example.org"
                if change == "subject":
                    message.replace_header("Subject", "Unrelated")
                envelope.original_content = message.as_bytes()
                with patch.object(relay, "forward") as send:
                    self.assertTrue(self.submit(relay.Relay(CONFIG), envelope).startswith("550"))
                    send.assert_not_called()

    def test_even_ambiguous_acceptance_consumes_attempt(self):
        for failure in (None, TimeoutError):
            message, envelope = self.prepare()
            envelope.original_content = message.as_bytes()
            handler = relay.Relay(CONFIG)
            with patch.object(relay, "forward", side_effect=failure) as send:
                self.assertTrue(self.submit(handler, envelope).startswith("451" if failure else "250"))
                self.assertTrue(self.submit(handler, envelope).startswith("550"))
                send.assert_called_once()

    def prepare(self):
        message = EmailMessage()
        message["Subject"] = f"Inquiry {ID} Status Changed"
        message["From"], message["To"] = CONFIG["sender"], CONFIG["recipient"]
        message.set_content(f"Inquiry {ID} from New to Reviewed", subtype="html")
        return message, SimpleNamespace(mail_from=CONFIG["sender"], rcpt_tos=[CONFIG["recipient"]])

    def submit(self, handler, envelope):
        proof = self.folder / "inquiry"
        proof.write_text(ID)
        with patch.object(relay, "PROOF", proof), patch.object(relay, "RESULT", self.folder / "result"):
            return asyncio.run(handler.handle_DATA(None, None, envelope))
