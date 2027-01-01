"""One submission per disposable pilot. The upstream SMTP reply precedes acceptance."""
import asyncio
import hmac
import json
import logging
import smtplib
import ssl
import sys
from contextlib import suppress
from email import policy
from email.parser import BytesParser
from http.client import HTTPConnection
from pathlib import Path
from uuid import UUID

PROOF = Path("/proof/inquiry")
RESULT = Path("/state/result")


def valid_message(data, sender, recipient, inquiry):
    try:
        if str(UUID(inquiry)) != inquiry:
            return False
    except ValueError:
        return False
    message = BytesParser(policy=policy.default).parsebytes(data)
    if (any(key.lower().startswith("resent-") for key in message)
            or any(key in message for key in ("Cc", "Bcc", "Reply-To", "Sender"))
            or message.get_all("Subject") != [f"Inquiry {inquiry} Status Changed"]):
        return False
    for header, value in (("From", sender), ("To", recipient)):
        if len(message.get_all(header, [])) != 1 or [a.addr_spec for a in message[header].addresses] != [value]:
            return False

    # The pinned gateway emits exactly one plain and one HTML alternative.
    parts = list(message.walk())
    if ([part.get_content_type() for part in parts] != ["multipart/alternative", "text/plain", "text/html"]
            or (message.preamble or "").strip() or (message.epilogue or "").strip()):
        return False
    text = f"Your inquiry {inquiry} status has changed from New to Reviewed."
    return (parts[1].get_content().strip() == text and parts[2].get_content().strip() == f"<p>{text}</p>"
            and not any(part.defects or part.get_filename() or "Content-Disposition" in part
                        or any(header.defects for header in part.values()) for part in parts))


def forward(config, data):
    # Use the same verified TLS client for Mailpit and Zoho. No redirects, MX lookups or retries.
    context = ssl.create_default_context(cafile="/run/sink.crt" if config["agent"] == "offline" else None)
    smtp = smtplib.SMTP_SSL(config["smtp_host"], 465, local_hostname="pilot.example.test",
                            timeout=7, context=context)
    try:
        smtp.login("emailapikey", config["smtp_password"])
        RESULT.write_text("attempted")
        if smtp.sendmail(config["sender"], [config["recipient"]], data):
            raise smtplib.SMTPRecipientsRefused({})
        # DATA succeeded. Persist this even if the client disconnects or QUIT fails.
        RESULT.write_text("accepted")
    finally:
        with suppress(OSError):
            smtp.quit()
        with suppress(OSError):
            smtp.close()


class Relay:
    def __init__(self, config):
        self.config = config

    def authenticate(self, server, session, envelope, mechanism, credentials):
        from aiosmtpd.smtp import AuthResult, LoginPassword

        ok = (isinstance(credentials, LoginPassword) and credentials.login == b"pilot" and
              hmac.compare_digest(credentials.password, self.config["relay_password"].encode()))
        return AuthResult(success=ok, handled=False)

    async def handle_DATA(self, server, session, envelope):
        # An exclusive claim survives a relay restart within this one Compose project.
        try:
            RESULT.touch(exist_ok=False)
        except FileExistsError:
            return "550 Already attempted"
        config = self.config
        try:
            inquiry = PROOF.read_text(encoding="ascii")
            if (envelope.mail_from != config["sender"] or envelope.rcpt_tos != [config["recipient"]]
                    or not valid_message(envelope.original_content, config["sender"], config["recipient"], inquiry)):
                RESULT.write_text("mismatch")
                return "550 Unexpected envelope or message"
            RESULT.write_text("connecting")
            await asyncio.to_thread(forward, config, envelope.original_content)
            return "250 Accepted"
        except smtplib.SMTPAuthenticationError:
            RESULT.write_text("authentication")
        except smtplib.SMTPRecipientsRefused:
            RESULT.write_text("rejected")
        except (smtplib.SMTPSenderRefused, smtplib.SMTPDataError) as error:
            if 400 <= error.smtp_code < 600:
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
