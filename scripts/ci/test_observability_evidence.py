import json
import unittest
from observability_evidence import burst, sustained, SIGNALS


class EvidenceTests(unittest.TestCase):
    def test_summary_excludes_unknown_keys_strings_and_identifiers(self):
        tainted = {"secret": "PRIVATE", "queuedBytes": "PRIVATE", "oldestAgeMs": 4}
        replica = dict(delivery=dict(**tainted, signals={signal: {"accepted": 8, "id": "PRIVATE"}
                                                        for signal in SIGNALS}))
        stores = dict(compactions=[], series=[3], streams=["PRIVATE"], refusals=[], failed=[])
        output = sustained(dict(**tainted, peaks={"PRIVATE-loki-1.bytes": 10, "PRIVATE": 6},
                                before=stores, after=stores, baseline=[replica], producers=[replica],
                                latencyMs=[2, 3, 8], queryP95Ms=float("nan")), "PRIVATE")
        self.assertEqual(output["peaks"], {"loki.bytes": 10})
        self.assertEqual(output["producers"][0]["logs"], {"accepted": 8})
        self.assertIsNone(output["after"]["compactions"])
        self.assertNotIn("PRIVATE", json.dumps(output, allow_nan=False))
        self.assertEqual(burst(dict(statuses={"200": 12, "PRIVATE": 55}, application="PRIVATE")),
                         {"statuses": {"200": 12}})
