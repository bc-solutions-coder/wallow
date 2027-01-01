"""Exercise the packaged topology policy without connecting to a Docker daemon."""
import importlib.util
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

source = Path(__file__).resolve().parents[1] / "gateway/check_runtime.py"
spec = importlib.util.spec_from_file_location("check_runtime", source)
runtime = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runtime)


class GatewayTopologyTests(unittest.TestCase):
    def setUp(self):
        self.command = ["check_runtime.py", "--gateway", "gateway", "--host", "private.example",
                        "--sender", "client", "--delivery", "mail", "--relay", "relay",
                        "--additional-sender", "second", "reports"]
        self.links = {}
        self.resources = {("container", "gateway"): {"Id": "gateway", "NetworkSettings": {"Networks": self.links}}}
        for name, role, peer in (("client", "sender", "api"), ("mail", "delivery", "relay"),
                                 ("second", "reports", "reports")):
            self.links[name] = {"NetworkID": name, "Aliases": ["private.example"]}
            self.resources["network", name] = {
                "Id": name, "Driver": "bridge", "Internal": True, "Containers": {"gateway": {}, peer: {}},
                "Labels": {"com.docker.compose.network": role},
            }
            self.resources["container", peer] = {"Id": peer, "State": {"Running": True}}

    def verify(self, *app):
        with patch.object(sys, "argv", self.command + list(app)), patch.object(runtime, "check_container"), \
                patch.object(runtime, "inspect", side_effect=lambda kind, name: self.resources[kind, name]):
            runtime.main()

    def test_before_api_requires_an_empty_sender_network(self):
        with self.assertRaises(SystemExit):
            self.verify("--before-api")
        del self.resources["network", "client"]["Containers"]["api"]
        self.verify("--before-api")

    def test_every_sender_requires_the_approved_name(self):
        self.verify("--caller", "api")
        self.links["second"]["Aliases"] = ["other.example"]
        with self.assertRaises(SystemExit):
            self.verify("--caller", "api")

    def test_rejects_role_changes_unapproved_peers_and_shared_identities(self):
        delivery = self.resources["network", "mail"]
        for field, value in (("Internal", False), ("Labels", {"com.docker.compose.network": "sender"}),
                             ("Containers", {"gateway": {}, "relay": {}, "unknown": {}})):
            with self.subTest(field=field), patch.dict(delivery, {field: value}), self.assertRaises(SystemExit):
                self.verify("--caller", "api")
        delivery["Containers"] = {"gateway": {}, "api": {}}
        self.resources["container", "relay"]["Id"] = "api"
        with self.assertRaises(SystemExit):
            self.verify("--caller", "api")
