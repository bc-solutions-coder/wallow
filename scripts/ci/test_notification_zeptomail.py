"""Offline tests for the single-send ZeptoMail fixture. Never use provider credentials."""
import argparse
import asyncio
import importlib.util
import io
import json
import os
import shutil
import smtplib
import ssl
import subprocess
import sys
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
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
        self.folder = Path(directory.name).resolve()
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

    def test_missing_private_file_points_to_init_without_disclosing_the_path(self):
        missing = self.folder / "absent-private.json"
        result = subprocess.run([sys.executable, pilot.__file__, "check", "--secrets", missing], capture_output=True)
        self.assertNotEqual(result.returncode, 0)
        self.assertIn(b"init", result.stderr)
        self.assertNotIn(b"Docker", result.stderr)
        self.assertNotIn(missing.name.encode(), result.stderr)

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

    def test_keep_secrets_and_staging_out_of_mounted_paths(self):
        checkout = self.folder / "checkout"
        mounted = checkout / "api/src/Wallow.Api"
        mounted.mkdir(parents=True)
        alias = self.folder / "alias"
        alias.symlink_to(mounted)
        with patch.object(pilot, "ROOT", checkout):
            for folder in (mounted, alias, checkout / "api/tests/bin/Release"):
                with self.assertRaises(ValueError):
                    pilot.initialize(folder / "private.json")
            self.assertFalse((mounted / "private.json").exists())
            with self.assertRaises(ValueError):
                pilot.stage(mounted, CONFIG)
            unsafe = mounted / "private.json"
            unsafe.write_text(json.dumps(CONFIG))
            unsafe.chmod(0o600)
            with self.assertRaises(ValueError):
                pilot.read_config(alias / unsafe.name)
            for folder in (self.folder, checkout / "docker/notification-secrets"):
                path = folder / "other.json"
                pilot.initialize(path)
                path.write_text(json.dumps(CONFIG))
                self.assertEqual(pilot.read_config(path), CONFIG)
            unsafe.unlink()
            unsafe.hardlink_to(self.path)
            self.path.write_text(json.dumps(CONFIG))
            with self.assertRaises(ValueError):
                pilot.read_config(self.path)

    def test_resolved_external_build_volume_cannot_contain_secrets(self):
        project = self.folder / "tests"
        output = project / "bin/Release/net11.0"
        output.parent.mkdir(parents=True)
        storage = self.folder / "storage"
        storage.mkdir()
        output.symlink_to(storage)
        with patch.object(pilot, "OUTPUT", output):
            with self.assertRaises(ValueError):
                pilot.initialize(storage / "private.json")
            with self.assertRaises(ValueError):
                pilot.stage(storage, CONFIG)

    def test_build_uses_pinned_sdk_directory(self):
        with patch.object(sys, "argv", ["pilot", "offline"]), patch.object(
                subprocess, "run", side_effect=subprocess.CalledProcessError(1, "dotnet")) as build:
            with self.assertRaises(subprocess.CalledProcessError):
                pilot.main()
            self.assertEqual(build.call_args.kwargs["cwd"], ROOT / "api")

    @unittest.skipUnless(shutil.which("docker") and shutil.which("openssl"), "requires Docker Compose and OpenSSL")
    def test_rendered_isolation_for_both_profiles(self):
        with patch.dict(os.environ, COMPOSE_PROFILES="offline", COMPOSE_PROJECT_NAME="other"):
            for offline in (True, False):
                work = self.folder / ("wallow-zepto-_offline_" if offline else "wallow-zepto-_render_")
                work.mkdir(mode=0o700)
                pilot.stage(work, CONFIG | {"agent": "offline"} if offline else CONFIG)
                self.assertEqual((work / "sink.auth").exists(), offline)
                compose = pilot.compose_for(work, offline)
                rendered = compose("config", "--format", "json").stdout
                self.assertNotIn(CONFIG["smtp_password"].encode(), rendered)
                model = json.loads(rendered)
                pilot.check_isolation(model, offline, work)
                self.assertEqual(model["services"]["relay"]["image"], "wallow-zepto-relay:" + work.name)
                with self.assertRaises(ValueError):
                    pilot.check_isolation(model, not offline, work)
                journey = model["services"]["journey"]
                for section, change in [
                    (journey, dict(ports=[{"published": "80"}])),
                    (journey, dict(networks=["sender", "wallow-test", "provider"])),
                    (journey, dict(volumes=journey["volumes"] + [dict(type="bind", read_only=True,
                                                                       source=str(work / "relay.json"))])),
                    (model["networks"]["provider"], dict(external=True)),
                    (model["volumes"]["test_postgres_data"], dict(name="shared")),
                ]:
                    with patch.dict(section, change), self.assertRaises(ValueError):
                        pilot.check_isolation(model, offline, work)

    def test_report_only_known_status_and_valid_id(self):
        (self.folder / "proof").mkdir()
        (self.folder / "state").mkdir()
        for inquiry, status, expected in [(ID, "attempted", "unknown"), (ID, "accepted", "SMTP accepted"),
                                          ("invalid", "unknown data", "ID unavailable")]:
            (self.folder / "proof/inquiry").write_text(inquiry)
            (self.folder / "state/result").write_text(status)
            with redirect_stderr(io.StringIO()) as output:
                pilot.report_incomplete(self.folder, False)
            self.assertIn(expected, output.getvalue())
            self.assertNotIn("invalid", output.getvalue())
            self.assertNotIn("unknown data", output.getvalue())
            if inquiry == ID:
                self.assertIn(ID, output.getvalue())

    def test_incomplete_provider_run_preserves_evidence_despite_failed_cleanup(self):
        (self.folder / "proof").mkdir()
        (self.folder / "state").mkdir()
        (self.folder / "proof/inquiry").write_text(ID)
        (self.folder / "state/result").write_text("accepted")
        for failure in (ValueError, KeyboardInterrupt, subprocess.TimeoutExpired):
            def compose(command, *args, **kwargs):
                if command == "run" and failure == KeyboardInterrupt:
                    raise KeyboardInterrupt()
                if command == "run" and failure == subprocess.TimeoutExpired:
                    raise subprocess.TimeoutExpired("run", 300)
                if command == "down":
                    raise subprocess.CalledProcessError(1, "down")
                return subprocess.CompletedProcess(command, int(command == "run"), b"{}", CONFIG["smtp_password"])

            with (
                patch.object(pilot, "compose_for", return_value=compose),
                patch.object(pilot, "check_isolation"),
                patch.object(subprocess, "run") as docker,
                redirect_stdout(io.StringIO()) as stdout,
                redirect_stderr(io.StringIO()) as stderr,
                self.assertRaises(failure),
            ):
                pilot.run(self.folder, CONFIG)
            self.assertIn(ID, stderr.getvalue())
            self.assertIn("SMTP accepted", stderr.getvalue())
            self.assertIn("Check remaining Docker resources", stderr.getvalue())
            self.assertNotIn(CONFIG["smtp_password"], stdout.getvalue() + stderr.getvalue())
            self.assertEqual(docker.call_args.args[0][:3], ["docker", "image", "rm"])
            if failure != ValueError:
                self.assertEqual(docker.call_args_list[1].args[0][:3], ["docker", "rm", "-f"])

    def test_wrong_recipient_copies_or_subject_never_reach_smtp(self):
        for change in ("envelope", "copy", "subject", "resent", "plain", "html", "extra", "attachment"):
            with self.subTest(change=change):
                message, envelope = self.prepare()
                if change == "envelope":
                    envelope.rcpt_tos.append("extra@example.org")
                if change == "copy":
                    message["Cc"] = "extra@example.org"
                if change == "resent":
                    message["Resent-Bcc"] = "extra@example.org"
                if change == "plain":
                    message.get_payload(0).set_content("Staff only")
                if change == "html":
                    html = message.get_payload(1)
                    html.set_content(html.get_content() + "<p>Staff only</p>", subtype="html")
                if change == "extra":
                    message.add_alternative("Staff only")
                if change == "attachment":
                    message.add_attachment(b"Staff only", maintype="application", subtype="octet-stream")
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
                self.assertTrue(self.submit(relay.Relay(CONFIG), envelope).startswith("550"))
                send.assert_called_once()

    def test_smtp_login_refusal_stops_before_data(self):
        message, envelope = self.prepare()
        envelope.original_content = message.as_bytes()
        with patch.object(smtplib, "SMTP_SSL") as connect:
            smtp = connect.return_value
            smtp.login.side_effect = smtplib.SMTPAuthenticationError(535, b"refused")
            self.assertTrue(self.submit(relay.Relay(CONFIG), envelope).startswith("451"))
            self.assertEqual((self.folder / "result").read_text(), "authentication")
            smtp.sendmail.assert_not_called()

    def test_smtp_data_outcomes_survive_quit_failure(self):
        for error, outcome in [(None, "accepted"), (TimeoutError(), "attempted"),
                               (smtplib.SMTPDataError(-1, b"invalid"), "attempted"),
                               (smtplib.SMTPDataError(451, b"later"), "rejected"),
                               (smtplib.SMTPDataError(550, b"refused"), "rejected")]:
            with self.subTest(error=error), patch.object(smtplib, "SMTP_SSL") as connect:
                smtp = connect.return_value
                smtp.sendmail.return_value = {}
                smtp.sendmail.side_effect = error
                smtp.quit.side_effect = smtplib.SMTPResponseException(500, b"quit")
                message, envelope = self.prepare()
                envelope.original_content = message.as_bytes()
                reply = self.submit(relay.Relay(CONFIG), envelope)
                self.assertTrue(reply.startswith("451" if error else "250"))
                self.assertEqual((self.folder / "result").read_text(), outcome)
                self.assertEqual(connect.call_args.args, (CONFIG["smtp_host"], 465))
                context = connect.call_args.kwargs["context"]
                self.assertTrue(context.check_hostname)
                self.assertEqual(context.verify_mode, ssl.CERT_REQUIRED)
                smtp.login.assert_called_once_with("emailapikey", CONFIG["smtp_password"])
                smtp.sendmail.assert_called_once_with(CONFIG["sender"], [CONFIG["recipient"]], envelope.original_content)
                smtp.close.assert_called_once()

    def prepare(self):
        (self.folder / "result").unlink(missing_ok=True)
        message = EmailMessage()
        message["Subject"] = f"Inquiry {ID} Status Changed"
        message["From"], message["To"] = CONFIG["sender"], CONFIG["recipient"]
        text = f"Your inquiry {ID} status has changed from New to Reviewed."
        message.set_content(text)
        message.add_alternative(f"<p>{text}</p>", subtype="html")
        return message, SimpleNamespace(mail_from=CONFIG["sender"], rcpt_tos=[CONFIG["recipient"]])

    def submit(self, handler, envelope):
        proof = self.folder / "inquiry"
        proof.write_text(ID)
        with patch.object(relay, "PROOF", proof), patch.object(relay, "RESULT", self.folder / "result"):
            return asyncio.run(handler.handle_DATA(None, None, envelope))
