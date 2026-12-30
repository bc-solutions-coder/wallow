"""Exercise private registration, read-back and outage handling without a running stack."""
import hashlib
import json
import os
from pathlib import Path
import runpy
import unittest
from unittest.mock import patch

probe = runpy.run_path(str(Path(__file__).with_name("verify-freshness.py")))
state = probe["measure"].__globals__
credentials = {"PROBE_REGISTRATION": "registration", "PROBE_CREDENTIAL": "credential.secret"}


class FreshnessTests(unittest.TestCase):
    @patch.dict(os.environ, {**credentials, "GATEWAY_MANAGEMENT_SECRET": "management"}, clear=True)
    def test_registration_sends_only_verifier_to_private_listener(self):
        requests = []

        def call(url, body, method, headers):
            requests.append((url, body, method, headers))
            return {"RegistrationId": "registration", "Revision": 1}

        with patch.dict(state, call=call):
            probe["provision"]()
        url, desired, method, headers = requests[0]
        self.assertEqual("http://gateway:8081/control/v1/registrations/registration", url)
        self.assertEqual("PUT", method)
        self.assertEqual({"Authorization": "Bearer management"}, headers)
        self.assertNotIn("secret", json.dumps(desired))
        self.assertEqual(hashlib.sha256(b"secret").hexdigest(), desired["credentials"][0]["verifier"])

    @patch.dict(os.environ, credentials, clear=True)
    def test_gateway_outage_and_partial_success_report_independent_misses(self):
        def call(url, body, headers):
            self.assertEqual("Bearer credential.secret", headers["Authorization"])
            if url.endswith("logs"):
                return {"partialSuccess": {"rejectedLogRecords": "1"}}
            if url.endswith("metrics"):
                return None
            raise TimeoutError()

        with patch.dict(state, call=call):
            outcome = probe["measure"]()
        self.assertEqual({"logs": "partial", "traces": "write", "metrics": "write"}, outcome)
        series = {}
        for now in [100, 160, 220]:
            series = probe["update"](series, outcome, now)
        for signal in probe["SIGNALS"]:
            self.assertEqual(3, series[signal]["consecutive_failures"])
            self.assertNotIn("last_success_timestamp_seconds", series[signal])
        healthy = probe["update"](series, dict.fromkeys(outcome, 1.5), 280)
        recovered = probe["update"](healthy, outcome, 340)
        for signal in probe["SIGNALS"]:
            self.assertEqual(0, healthy[signal]["consecutive_failures"])
            self.assertEqual(1, recovered[signal]["consecutive_failures"])
            self.assertEqual(280, recovered[signal]["last_success_timestamp_seconds"])

    def test_read_back_requires_current_observations(self):
        now = 123456789000
        trace = "b" * 32

        def call(url):
            if "loki" in url:
                self.assertIn(trace, url)
                return {"data": {"result": [{"values": [[str(now), "wallow.probe"]]}]}}
            if "tempo" in url:
                self.assertTrue(url.endswith(trace))
                return {"batches": [{"scopeSpans": [{"spans": [{"name": "wallow.probe"}]}]}]}
            self.assertNotIn(trace, url)
            return {"data": {"result": [{"value": [0, "123456789"]}]}}

        with patch.dict(state, call=call):
            for signal in probe["SIGNALS"]:
                self.assertTrue(probe["found"](signal, now, trace))
            self.assertFalse(probe["found"]("metrics", now + 1000, trace))


if __name__ == "__main__":
    unittest.main()
