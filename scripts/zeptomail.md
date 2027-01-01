# Test one Wallow email through ZeptoMail

Use an isolated Docker project from the repository root. You need Python
3.11+, OpenSSL, the SDK pinned in `api/global.json`, and local Docker with
Linux containers, BuildKit and Compose 2.24.4 or later. On Windows use WSL
with a Linux filesystem. The checkout and temporary directory must be
available for local Docker bind mounts. Keep the temporary directory outside
the checkout. Set `TMPDIR` to a private directory there if needed. No
production database, account sign-in or existing Wallow stack is required.

## 1. Prove delivery locally

```sh
python3 scripts/test-zeptomail.py offline
```

This is also the default when no action is supplied. It ignores the private
file, builds the API tests in Release mode and sends one synthetic guest
inquiry status change through the worker, the packaged Apprise TLS gateway
and a one-shot relay to an internal Mailpit sink. The sink requires a
disposable SMTP login over TLS. Expect
`Exactly one matching Mailpit receipt` and a zero exit status. Wallow verifies
one committed transition, one queued operation, one accepted message and
an empty login mail server. The relay checks the envelope, subject, sender,
recipient and both the plain text and HTML against the inquiry ID. It
rejects copies, attachments and additional body parts. The offline run
also reads Mailpit's raw receipt independently.

No host ports are published. Runtime networks are internal. Initial builds
may need Internet access for NuGet, Docker images and hash-pinned Python
packages. On a host with a private package proxy, set `PIP_CERT` to the
trusted CA bundle path for the Docker build. It is mounted only during
dependency installation. Use `--no-build` only with current API Release
output. The relay uses Docker's build cache.

## 2. Prepare the private settings

```sh
python3 scripts/test-zeptomail.py init
```

Edit **`docker/notification-secrets/zeptomail.json`** locally. The command
creates an owner-only copy of [the sample](../docker/zeptomail.secrets.example.json)
and refuses to overwrite it. The private directory is excluded from Git
and the root Docker build context. Never put a credential in the tracked
sample. You can instead use `--secrets /absolute/private/path.json` on
init, check and provider commands. The runner rejects files in the checkout
outside `docker/notification-secrets/`, including paths that resolve into
the mounted API source or build output. Use a regular file without links
and restrict it to your user (`chmod 600` on Linux and macOS).

| Field | What to enter |
| --- | --- |
| `agent` | Start with `sandbox`. Confirm the Agent has the sandbox badge in Zoho. |
| `smtp_host` | Copy the SMTP server from that Agent's SMTP/API tab. The sample uses the US host. Supply a hostname only. |
| `smtp_password` | The Agent's SMTP password. Keep the full value, including punctuation. Use JSON escaping for quotes or backslashes. |
| `sender` | A single From address on your verified domain. |
| `recipient` | One test inbox you control, different from the sender. Use a bare address with a lowercase domain. |

The relay uses `emailapikey` and verified implicit TLS on port 465. Check
[Zoho SMTP settings](https://www.zoho.com/cpaas/help/smtp-home.html) and the
[regional SMTP list](https://www.zoho.com/cpaas/articles/sending-transactional-emails-from-intranet.html).
Allow outbound TCP 465 and the Docker host's public IP in any applicable
provider restrictions. If your Agent uses a different host, stop and verify
the regional endpoint before changing the allowlist.

```sh
python3 scripts/test-zeptomail.py check
```

This checks the local shape and permissions without connecting to Docker
or Zoho. **The Agent password determines whether Zoho delivers email.**
The script cannot detect a live password mistakenly labeled as sandbox.

## 3. Send one sandbox submission

Create a [Zoho sandbox Agent](https://www.zoho.com/cpaas/help/agent-sandbox.html)
with your verified domain. Check the credential belongs to that Agent.
Only run the following command when you authorize one external submission.

```sh
python3 scripts/test-zeptomail.py sandbox --confirm-send
```

The requested mode must match the private file. Only the relay joins the
outbound network. Its code connects to the configured ZeptoMail hostname
and fixed port. Compose network isolation does not enforce a host firewall
allowlist. Use a trusted Docker daemon and host. The relay receives a
temporary read-only configuration containing the SMTP password in a
private working directory. Wallow and Apprise receive separate disposable
logins. No provider credential is passed in command arguments, environment
variables or image layers.

The terminal prints a synthetic inquiry ID. Check the Agent's processed
email log for `Inquiry <id> Status Changed` and exactly one recipient.
Sandbox processing does not deliver to a real inbox. Check simulated
bounces separately using Zoho's sandbox instructions.

## 4. Optional controlled live delivery

Use a separate private file for the approved live Agent. Create it with
`python3 scripts/test-zeptomail.py init --secrets "$HOME/.config/wallow/zeptomail-live.json"`.
Set `agent` to `live`, supply its own credentials, and confirm the sender
and single recipient before authorizing the send.

```sh
python3 scripts/test-zeptomail.py check --secrets "$HOME/.config/wallow/zeptomail-live.json"
python3 scripts/test-zeptomail.py live --secrets "$HOME/.config/wallow/zeptomail-live.json" --confirm-send
```

Check one independent inbox receipt and zero receipts at a separate control
inbox. Inspect SPF, DKIM, DMARC alignment, content and latency. SMTP acceptance
alone cannot establish delivery. Follow the [acceptance checklist](notifications/acceptance.md)
before considering activation. This fixture never changes production routes.

## Failures and cleanup

A test may have reached the provider even if the worker times out. The relay
claims its single attempt before contacting upstream. That claim survives
a relay restart within the same run. **Each new invocation creates a new
inquiry and can send again.** If a test fails, save the printed inquiry ID
and outcome. `SMTP accepted` means the server acknowledged the message even
if later checks failed. `SMTP outcome unknown` can also mean it arrived.
Check the Agent log and mailbox before repeating. If the ID is unavailable,
use the run time and recipient. A rejected login calls for checking the
SMTP password, region and IP policy. Never share the file or raw Docker
inspection output.

The runner removes its own project, volumes, image tag and temporary files
on normal exit. It retains your private input file. After a hard interruption
or a cleanup warning, look for the printed `wallow-zepto-…` name. It
identifies both the Compose project and its private directory under the
system temporary directory. Remove only that run's resources. A cleanup
failure after verified acceptance does not require another send. Revoke
exposed or unused credentials in Zoho.
