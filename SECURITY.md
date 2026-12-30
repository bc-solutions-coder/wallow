# Security Policy

## Supported Versions

Only the current released version of each component receives security fixes.
Older releases are unsupported. Components release independently. Use the
[release history](https://github.com/bc-solutions-coder/wallow/releases) to find
the latest release with the matching tag prefix.

| Component | Supported version | Release tag |
| --- | --- | --- |
| Wallow platform | Current release only | `vX.Y.Z` |
| `@bc-solutions-coder/sdk` | Current release only | `sdk-vX.Y.Z` |
| `@bc-solutions-coder/api-errors` | Current release only | `api-errors-vX.Y.Z` |
| `@bc-solutions-coder/telemetry` | Current release only | `telemetry-vX.Y.Z` |

The [version manifest](.release-please-manifest.json) records versions in the
checkout. See [versioning](docs/operations/versioning.md) for the distinction
between a release change and an available artifact.

## Reporting a Vulnerability

If you discover a security vulnerability in Wallow, please report it responsibly.

**Do NOT open a public GitHub issue for security vulnerabilities.**

Email **BC@bcordes.dev** privately or use
[GitHub private reporting](https://github.com/bc-solutions-coder/wallow/security/advisories/new)
when available. Include the following information.

- A description of the vulnerability
- Steps to reproduce the issue
- Any relevant logs, screenshots, or proof-of-concept code
- The affected version(s)

### What to Expect

- **Acknowledgment:** You will receive a response within 48 hours confirming receipt of your report.
- **Updates:** You can expect status updates at least every 7 days until the issue is resolved.
- **Resolution:** If the vulnerability is accepted, a fix will be developed and released as a patch. You will be credited in the release notes unless you prefer to remain anonymous.
- **Declined reports:** If the reported issue is not considered a vulnerability, you will receive an explanation of why it was declined.

## Disclosure Policy

We follow coordinated disclosure. Please allow us a reasonable timeframe to address the vulnerability before disclosing it publicly. We aim to release patches within 30 days of a confirmed vulnerability.
