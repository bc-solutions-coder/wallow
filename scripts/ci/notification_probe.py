"""Fixed HTTPS ingress and read-only Mailpit observer on two isolated networks."""

import base64
import hmac
import http.client
import json
import os
import ssl
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

sender = base64.b64encode(b"wallow:" + os.environ["APPRISE_TEST_SENDER_PASSWORD"].encode())
attempts = []


class Probe(BaseHTTPRequestHandler):
    def reply(self, status, body):
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path == "/attempts":
            return self.reply(200, json.dumps(attempts).encode())
        if not self.path.startswith("/api/v1/message"):
            return self.send_error(404)
        sink = http.client.HTTPConnection("apprise-mailpit", 8025, timeout=5)
        sink.request("GET", self.path)
        response = sink.getresponse()
        self.reply(response.status, response.read())

    def do_POST(self):
        auth = self.headers.get("Authorization", "")
        if self.path != "/notify/wallowtest" or not hmac.compare_digest(
            auth.encode(), b"Basic " + sender
        ):
            return self.send_error(403)
        body = self.rfile.read(int(self.headers["Content-Length"]))
        payload = json.loads(body)
        attempt = {"title": payload["title"], "body": payload["body"], "outcome": "pending"}
        if not Path("/fixture/identity").exists():
            attempts.append(attempt)
        api = http.client.HTTPConnection("apprise", 8000, timeout=10)
        try:
            api.request("POST", self.path, body, {
                "Content-Type": "application/json", "Accept": "application/json",
                "Authorization": auth,
            })
            response = api.getresponse()
            result = response.read()
        except OSError:
            attempt["outcome"] = "unavailable"
            return self.reply(503, b"{}")
        if response.status == 200:
            attempt["outcome"] = "accepted"
            # Simulate a broken connection only after the real service accepted.
            drop = Path("/fixture/drop")
            if drop.exists():
                drop.unlink()
                attempt["outcome"] = "dropped"
                self.close_connection = True
                return
        else:
            attempt["outcome"] = "rejected"
        self.reply(response.status, result)


server = HTTPServer(("0.0.0.0", 443), Probe)
tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
tls.load_cert_chain("/fixture/probe.crt", "/probe.key")
server.socket = tls.wrap_socket(server.socket, server_side=True)
server.serve_forever()
