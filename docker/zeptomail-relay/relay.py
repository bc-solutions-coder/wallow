"""One submission per disposable pilot. The upstream SMTP reply precedes acceptance."""
import asyncio
import hmac
import json
import logging
import re
import smtplib
import ssl
import sys
from email import policy
from email.parser import BytesParser
from http.client import HTTPConnection
from pathlib import Path

PROOF = Path("/proof/inquiry")
RESULT = Path("/tmp/result")


def valid_message(data, sender, recipient, inquiry):
    message = BytesParser(policy=policy.default).parsebytes(data)
    if (message.defects or "Cc" in message or "Bcc" in message or "Resent-To" in message
            or len(message.get_all("Subject", [])) != 1 or message["Subject"] != f"Inquiry {inquiry} Status Changed"
            or not re.fullmatch(r"[a-f0-9-]{36}", inquiry)):
        return False
    for header, value in (("From", sender), ("To", recipient)):
        if len(message.get_all(header, [])) != 1 or [a.addr_spec for a in message[header].addresses] != [value]:
            return False
    body = message.get_body(preferencelist=("html",))
    return (body is not None and "from New to Reviewed" in body.get_content()
            and inquiry in body.get_content() and not any(message.iter_attachments()))


def forward(config, data):
    # Use the same verified TLS client for Mailpit and Zoho. No redirects, MX lookups or retries.
    context = ssl.create_default_context(cafile="/run/sink.crt" if config["agent"] == "offline" else None)
    with smtplib.SMTP_SSL(config["smtp_host"], 465, local_hostname="pilot.example.test",
                          timeout=7, context=context) as smtp:
        smtp.login("emailapikey", config["smtp_password"])
        RESULT.write_text("attempted")
        if smtp.sendmail(config["sender"], [config["recipient"]], data):
            raise ValueError("Recipient refused")


class Relay:
    def __init__(self, config):
        self.config = config
        self.attempted = False

    def authenticate(self, server, session, envelope, mechanism, credentials):
        from aiosmtpd.smtp import AuthResult, LoginPassword

        ok = (isinstance(credentials, LoginPassword) and credentials.login == b"pilot" and
              hmac.compare_digest(credentials.password, self.config["relay_password"].encode()))
        return AuthResult(success=ok, handled=False)

    async def handle_DATA(self, server, session, envelope):
        # Claim before any I/O. Even a lost upstream acknowledgement consumes the one attempt.
        if self.attempted:
            return "550 Already attempted"
        self.attempted = True
        config = self.config
        try:
            inquiry = PROOF.read_text(encoding="ascii")
            if (envelope.mail_from != config["sender"] or envelope.rcpt_tos != [config["recipient"]]
                    or not valid_message(envelope.original_content, config["sender"], config["recipient"], inquiry)):
                RESULT.write_text("mismatch")
                return "550 Unexpected envelope or message"
            RESULT.write_text("connecting")
            await asyncio.to_thread(forward, config, envelope.original_content)
            RESULT.write_text("accepted")
            return "250 Accepted"
        except smtplib.SMTPAuthenticationError:
            RESULT.write_text("authentication")
        except (smtplib.SMTPRecipientsRefused, smtplib.SMTPSenderRefused, smtplib.SMTPDataError):
            RESULT.write_text("rejected")
        except OSError as error:
            # A connection loss during or after DATA can mask a successful submission.
            if RESULT.is_file() and RESULT.read_text() == "connecting":
                RESULT.write_text("tls" if isinstance(error, ssl.SSLError) else "connection")
        except Exception:
            # Do not propagate raw SMTP errors, headers or addresses to the server log.
            return "451 Submission unconfirmed"
        return "451 Submission unconfirmed"


async def serve(config):
    from aiosmtpd.smtp import SMTP

    relay = Relay(config)
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain("/run/relay.crt", "/run/relay.key")
    # TLS is mandatory at accept(), before SMTP starts. There is no STARTTLS listener.
    server = await asyncio.get_running_loop().create_server(
        lambda: SMTP(relay, authenticator=relay.authenticate, auth_required=True,
                     auth_require_tls=False, data_size_limit=65536, timeout=30),
        "0.0.0.0", 465, ssl=tls)
    Path("/tmp/ready").touch()
    async with server:
        await server.serve_forever()


def verify_sink(config):
    client = HTTPConnection("sink", 8025, timeout=5)
    client.request("GET", "/api/v1/messages")
    receipts = json.load(client.getresponse())
    if receipts["total"] != 1:
        return False
    client.request("GET", "/api/v1/message/" + receipts["messages"][0]["ID"] + "/raw")
    data = client.getresponse().read()
    return valid_message(data, config["sender"], config["recipient"], PROOF.read_text(encoding="ascii"))


if __name__ == "__main__":
    logging.disable(logging.CRITICAL)
    try:
        settings = json.loads(Path("/run/relay.json").read_bytes())
        if sys.argv[1:] == ["verify"]:
            result = RESULT.read_text()
            if result != "accepted" or (settings["agent"] == "offline" and not verify_sink(settings)):
                raise SystemExit("Relay receipt missing or unexpected.")
        else:
            asyncio.run(serve(settings))
    except Exception:
        raise SystemExit("Relay check failed. Reconcile the attempt before retrying.") from None
