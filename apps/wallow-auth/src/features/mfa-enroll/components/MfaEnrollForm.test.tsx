import { expectNavigationEscape } from "@bc-solutions-coder/testing/navigation-escape";
import { renderWithWallow } from "@bc-solutions-coder/testing/render-with-wallow";
import { FailureMessagesProvider } from "@bc-solutions-coder/ui";
import {
  createPassthroughHarness,
  PASSTHROUGH_HARNESS_BASE_URL,
  type SdkCall,
  type SdkHarness,
} from "@bc-solutions-coder/testing/sdk-harness";
import type { ReactElement } from "react";
import { page, userEvent } from "vitest/browser";
import { beforeEach, describe, expect, it, vi } from "vitest";

import { Route as mfaEnrollRoute } from "@app/routes/mfa/enroll";
import { failureMessages } from "@shared/lib/failure-messages";
import { MfaEnrollForm } from "./MfaEnrollForm";

/**
 * MFA enroll screen + its route, driven by a real SDK over a faked fetch (sdk-harness):
 * assertions read the recorded request, and each failure fixture is the body the controller
 * writes — a non-2xx whose bare `error` member becomes the screen's `code`. A 401 means the
 * enrollment session is gone, so it must NOT say "try again": no number of retries mints the
 * partial-auth cookie.
 *
 * `mfa-enroll-begin-setup` is a RETRY — enrollment fires on mount, so that branch is reachable
 * only once it has failed.
 */

// Hoisted so the vi.mock factory and the test bodies share the same spy.
const mocks = vi.hoisted(() => ({
  navigate: vi.fn(),
}));

vi.mock("@tanstack/react-router", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@tanstack/react-router")>()),
  useNavigate: () => mocks.navigate,
}));

const SECRET = "JBSWY3DPEHPK3PXP";
const QR_URI = "otpauth://totp/Wallow:user@test.local?secret=JBSWY3DPEHPK3PXP&issuer=Wallow";
const CODE = "123456";
const ENROLL_TOKEN = "enroll-token-abc123";
const BACKUP_CODES = ["aaaa-1111", "bbbb-2222", "cccc-3333"];
const RETURN_URL = "/connect/authorize?client_id=web";

/** The bail target for an unsafe returnUrl, matching the ConsentScreen port. */
const ERROR_HREF = "/error?reason=invalid_redirect_uri";

const VALIDATE_ENDPOINT = "/v1/identity/auth/redirect-uri/validate";
const EXTERNAL_URL = "https://client.example.com/callback?state=xyz&code=123";
const TOTP_ENDPOINT = "/v1/identity/mfa/enroll/totp";
const CONFIRM_ENDPOINT = "/v1/identity/mfa/enroll/confirm";
const EXCHANGE_ENDPOINT = "/v1/identity/mfa/enroll/exchange-token";

const OK = 200;
const BAD_REQUEST = 400;
const NOT_FOUND = 404;
const UNAUTHORIZED = 401;
const SERVER_ERROR = 500;

/** How one endpoint answers a single call. */
type EndpointResponder = () => Response | Promise<Response>;

/** `200 { secret, qrUri }` — `enroll/totp`'s only success. */
const okTotp: EndpointResponder = () =>
  Response.json({ secret: SECRET, qrUri: QR_URI }, { status: OK });

/** `200 { succeeded: true, backupCodes }` — `enroll/confirm`'s only success. */
const okConfirm: EndpointResponder = () =>
  Response.json({ succeeded: true, backupCodes: BACKUP_CODES }, { status: OK });

/** `200 { succeeded: true }` — the token exchange's only success. */
const okExchange: EndpointResponder = () => Response.json({ succeeded: true }, { status: OK });

/**
 * A failure carrying NO problem body at all, only the status — what the model reads as
 * `Client.UnrecognizedResponse` and words as the server's fault, whatever the status.
 */
function failWithStatus(status: number): EndpointResponder {
  return () => Response.json({}, { status });
}

/**
 * A refusal as the endpoints write it: RFC 7807 problem details with the catalog code under
 * `code` and its user-safe sentence under `detail`. `title` stays "Unknown error" so a screen
 * echoing the reason phrase is caught.
 */
function failWithCode(status: number, code: string, detail?: string): EndpointResponder {
  return () =>
    Response.json(
      {
        type: "about:blank",
        title: "Unknown error",
        status,
        code,
        ...(detail === undefined ? {} : { detail }),
      },
      { status },
    );
}

/** 401 `Mfa.SessionMissing`, as both `enroll/totp` and `enroll/confirm` write it. */
function failWithoutSession(status: number): EndpointResponder {
  return failWithCode(
    status,
    "Mfa.SessionMissing",
    "Start signing in again to continue with multi-factor authentication.",
  );
}

/** 400 `Mfa.CodeInvalid`: the code was wrong. */
function failWithBadCode(): EndpointResponder {
  return failWithCode(BAD_REQUEST, "Mfa.CodeInvalid", "The verification code is incorrect.");
}

/** Answer `first` once, then `rest` forever. */
function once(first: EndpointResponder, rest: EndpointResponder): EndpointResponder {
  let used = false;
  return () => {
    if (!used) {
      used = true;
      return first();
    }
    return rest();
  };
}

/**
 * Program the wire per ENDPOINT: one transport serves all three calls, so responses are
 * dispatched on the recorded path. Anything unlisted answers the happy body.
 */
function program(
  overrides: {
    totp?: EndpointResponder;
    confirm?: EndpointResponder;
    exchange?: EndpointResponder;
    validate?: EndpointResponder;
  } = {},
): void {
  const totp: EndpointResponder = overrides.totp ?? okTotp;
  const confirm: EndpointResponder = overrides.confirm ?? okConfirm;
  const exchange: EndpointResponder = overrides.exchange ?? okExchange;

  harness.respond((call: SdkCall) => {
    switch (call.path) {
      case VALIDATE_ENDPOINT: {
        return overrides.validate?.() ?? Response.json({ allowed: false });
      }
      case TOTP_ENDPOINT: {
        return totp();
      }
      case CONFIRM_ENDPOINT: {
        return confirm();
      }
      case EXCHANGE_ENDPOINT: {
        return exchange();
      }
      default: {
        return Response.json({}, { status: OK });
      }
    }
  });
}

/** Every recorded request to one endpoint, in order. */
function callsTo(path: string): readonly SdkCall[] {
  return harness.calls.filter((call: SdkCall) => call.path === path);
}

/**
 * Wait for the hand-off the screen makes with a bare `globalThis.location.href = …`
 * — vetoed and recorded by the project's navigation guard — and return it parsed.
 */
async function awaitHandoff(): Promise<URL> {
  const escape = await expectNavigationEscape();

  return new URL(escape.url);
}

/** That hand-off's this-origin-relative form: `destination.url` is absolute. */
function relative(url: URL): string {
  return url.pathname + url.search;
}

let harness: SdkHarness;

function renderWithClient(ui: ReactElement) {
  return renderWithWallow(ui, { harness, wrap: withRegistry });
}

/** The app registry the root mounts, so the expired hand-off link reads its sentence. */
function withRegistry(tree: ReactElement): ReactElement {
  return <FailureMessagesProvider registry={failureMessages}>{tree}</FailureMessagesProvider>;
}

function renderForm(props: { returnUrl?: string; enrollToken?: string } = {}) {
  return renderWithClient(<MfaEnrollForm {...props} />);
}

/** Wait for enrollment to land, i.e. for the confirm form to exist. */
async function waitForSecret(): Promise<void> {
  await expect.element(page.getByTestId("mfa-enroll-secret")).toBeInTheDocument();
}

/** Type the verification code and submit. */
async function submitCode(user: ReturnType<typeof userEvent.setup>, code: string = CODE) {
  if (code !== "") {
    await user.type(page.getByTestId("mfa-enroll-code"), code);
  }
  await user.click(page.getByTestId("mfa-enroll-submit"));
}

beforeEach(() => {
  vi.clearAllMocks();
  harness = createPassthroughHarness();
  program();
});

describe("MfaEnrollForm — starting enrollment", () => {
  it("asks the API for a secret on mount, passing nothing with it", async () => {
    // The empty request is the point: nothing is relayed alongside it, because the
    // `Identity.MfaPartial` cookie rides the same-origin request itself.
    renderForm();

    await vi.waitFor(() => {
      expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
    });
    const enroll: SdkCall | undefined = callsTo(TOTP_ENDPOINT)[0];
    expect(enroll?.method).toBe("POST");
    expect(enroll?.body).toBeUndefined();
    expect(enroll?.url).toBe(`${PASSTHROUGH_HARNESS_BASE_URL}${TOTP_ENDPOINT}`);
  });

  it("shows the QR code keyed to the otpauth uri the API returned", async () => {
    // The QR must encode the uri the API minted, not one the screen reassembled. `data-qr-uri`
    // is the seam for that; asserting on rendered SVG pixels would pin a library choice this
    // spec has no opinion about.
    renderForm();

    await expect.element(page.getByTestId("mfa-enroll-qr")).toHaveAttribute("data-qr-uri", QR_URI);
  });

  it("shows the secret for manual entry when the camera is not an option", async () => {
    // The fallback path for a user on the same device as their authenticator.
    renderForm();

    await expect.element(page.getByTestId("mfa-enroll-secret")).toMatchTextContent(SECRET);
  });

  it("wraps a full enrollment key at phone width without changing the key", async () => {
    await page.viewport(320, 640);
    const secret = SECRET.repeat(2);
    program({ totp: () => Response.json({ secret, qrUri: null }, { status: OK }) });
    renderForm();
    await waitForSecret();
    const field = page.getByTestId("mfa-enroll-secret").element();
    expect(field.textContent).toBe(secret);
    expect(field.scrollWidth).toBeLessThanOrEqual(field.clientWidth);
    expect(page.getByText(/scan this QR code/iu).query()).toBeNull();
  });

  it("shows the verification-code form once the secret arrives, with no error", async () => {
    renderForm();
    await waitForSecret();

    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-submit")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-error").query()).toBeNull();
  });

  it("still shows the secret and the form when the response carries no qr uri", async () => {
    // The QR is optional — a missing qrUri degrades to manual entry rather than blanking the
    // form. The positive half is load-bearing: "no QR element" is trivially true of a page
    // that rendered nothing.
    program({ totp: () => Response.json({ secret: SECRET, qrUri: null }, { status: OK }) });
    renderForm();
    await waitForSecret();

    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-qr").query()).toBeNull();
  });

  it("withholds the code form until the secret is in hand", async () => {
    // A code field with no secret behind it cannot be confirmed: the confirm body is
    // `{ secret, code }`. The trailing positive assertion keeps this honest — an empty stub
    // also has no code field.
    let release!: () => void;
    program({
      totp: async () =>
        await new Promise<Response>((resolve) => {
          release = () => {
            resolve(okTotp() as Response);
          };
        }),
    });
    renderForm();

    // Wait for the request to REACH the transport before releasing: the responder is what
    // hands `release` back, so releasing earlier would call an unassigned binding.
    await vi.waitFor(() => {
      expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
    });
    expect(page.getByTestId("mfa-enroll-code").query()).toBeNull();
    expect(page.getByTestId("mfa-enroll-secret").query()).toBeNull();

    release();
    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
  });

  it("shows no backup codes before the code is confirmed", async () => {
    // Backup codes are minted by `enroll/confirm`, not `enroll/totp`. Anchored against the
    // form that must be showing instead.
    renderForm();
    await waitForSecret();

    await expect.element(page.getByTestId("mfa-enroll-submit")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-backup-codes").query()).toBeNull();
  });

  it("offers a way out of enrollment", async () => {
    // A user who opened this by mistake must not be trapped in it.
    renderForm();
    await waitForSecret();

    await expect.element(page.getByTestId("mfa-enroll-cancel")).toHaveAttribute("href", "/");
  });
});

describe("MfaEnrollForm — the enrollment-token path", () => {
  it("exchanges the token for a session BEFORE asking for a secret", async () => {
    // Order is the entire contract: the exchange mints the `Identity.MfaPartial` cookie, so
    // `enroll/totp` fired first has no session to resolve and 401s. Per-endpoint call counts
    // cannot catch a reversed order — the recorded request LOG is the wire order itself.
    renderForm({ enrollToken: ENROLL_TOKEN });

    await vi.waitFor(() => {
      expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
    });
    expect(harness.calls.map((call: SdkCall) => call.path)).toEqual([
      EXCHANGE_ENDPOINT,
      TOTP_ENDPOINT,
    ]);
  });

  it("hands the token over verbatim", async () => {
    // The token is a data-protected blob, so any mangling fails to unprotect. It rides the
    // QUERY STRING, so it is read off `url`, not `path`.
    renderForm({ enrollToken: ENROLL_TOKEN });

    await vi.waitFor(() => {
      expect(callsTo(EXCHANGE_ENDPOINT)).toHaveLength(1);
    });
    const exchange: SdkCall | undefined = callsTo(EXCHANGE_ENDPOINT)[0];
    expect(new URL(exchange?.url ?? "").searchParams.get("token")).toBe(ENROLL_TOKEN);
  });

  it("skips the exchange entirely on the ordinary sign-in flow", async () => {
    // No token means the user arrived mid-login and already holds a partial-auth cookie.
    // Anchored on the enrollment that MUST still happen.
    renderForm();

    await vi.waitFor(() => {
      expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
    });
    expect(callsTo(EXCHANGE_ENDPOINT)).toHaveLength(0);
  });

  it("surfaces an error and does not enroll when the token is expired", async () => {
    // The token's lifetime is seconds, so expiry is easy to hit. Calling `enroll/totp` anyway
    // would just 401 and blame the wrong thing.
    program({ exchange: failWithStatus(BAD_REQUEST) });
    renderForm({ enrollToken: ENROLL_TOKEN });

    await expect.element(page.getByTestId("mfa-enroll-error")).toBeInTheDocument();
    expect(callsTo(TOTP_ENDPOINT)).toHaveLength(0);
  });
});

describe("MfaEnrollForm — when enrollment cannot start", () => {
  it("explains that setup could not begin", async () => {
    program({ totp: failWithStatus(SERVER_ERROR) });
    renderForm();

    await expect.element(page.getByTestId("mfa-enroll-error")).toMatchTextContent(/try again/iu);
  });

  it("says the session is gone rather than telling the user to retry", async () => {
    // `enroll/totp` has exactly one 401, `Mfa.SessionMissing`, and its detail is the copy.
    program({ totp: failWithoutSession(UNAUTHORIZED) });
    renderForm();

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/signing in again/iu);
  });

  it("offers begin-setup as the way back", async () => {
    program({ totp: failWithStatus(SERVER_ERROR) });
    renderForm();

    await expect.element(page.getByTestId("mfa-enroll-begin-setup")).toBeInTheDocument();
  });

  it("retries enrollment on begin-setup, clearing the standing error", async () => {
    // A stale error sitting above a freshly-minted QR code is a lie.
    program({ totp: once(failWithStatus(SERVER_ERROR), okTotp) });
    const user = userEvent.setup();
    renderForm();

    await expect.element(page.getByTestId("mfa-enroll-begin-setup")).toBeInTheDocument();
    await user.click(page.getByTestId("mfa-enroll-begin-setup"));

    await waitForSecret();
    expect(callsTo(TOTP_ENDPOINT)).toHaveLength(2);
    expect(page.getByTestId("mfa-enroll-error").query()).toBeNull();
  });
});

describe("MfaEnrollForm — confirming the code", () => {
  it("requires a code before calling the endpoint", async () => {
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user, "");

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/enter the verification code/iu);
    expect(callsTo(CONFIRM_ENDPOINT)).toHaveLength(0);
  });

  it("treats a whitespace-only code as blank", async () => {
    // Spaces are not a code: the guard trims before it decides.
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user, "   ");

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/enter the verification code/iu);
    expect(callsTo(CONFIRM_ENDPOINT)).toHaveLength(0);
  });

  it("sends the enrolled secret with the typed code, and nothing else", async () => {
    // The secret MUST be the one `enroll/totp` just minted: the server re-validates the TOTP
    // against the secret in the body before storing it. The exact-object assertion is also
    // what says nothing is relayed alongside those two fields.
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await vi.waitFor(() => {
      expect(callsTo(CONFIRM_ENDPOINT)).toHaveLength(1);
    });
    const confirm: SdkCall | undefined = callsTo(CONFIRM_ENDPOINT)[0];
    expect(confirm?.method).toBe("POST");
    expect(confirm?.body).toEqual({ secret: SECRET, code: CODE });
  });

  it("disables submit while the confirm call is in flight", async () => {
    // A double submit burns the TOTP window and mints backup codes twice.
    let release!: () => void;
    program({
      confirm: async () =>
        await new Promise<Response>((resolve) => {
          release = () => {
            resolve(okConfirm() as Response);
          };
        }),
    });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    // The button goes disabled a tick BEFORE `fetch` is reached, so wait for the request to
    // land before asserting and releasing.
    await vi.waitFor(() => {
      expect(callsTo(CONFIRM_ENDPOINT)).toHaveLength(1);
    });
    await expect.element(page.getByTestId("mfa-enroll-submit")).toBeDisabled();

    release();
    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
  });
});

describe("MfaEnrollForm — a confirmed code", () => {
  it("shows every code the API returned", async () => {
    // A truncated list locks the user out later.
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const panel = page.getByTestId("mfa-enroll-backup-codes");
    for (const backupCode of BACKUP_CODES) {
      await expect.element(panel).toMatchTextContent(backupCode);
    }
  });

  it("retires the code form once enrollment succeeds", async () => {
    // A live code box under the success state invites a second submit, which would regenerate
    // the codes the user is mid-way through writing down.
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-code").query()).toBeNull();
    expect(page.getByTestId("mfa-enroll-submit").query()).toBeNull();
  });

  it("shows the success state even when the API returns no codes", async () => {
    // An empty list is still a successful enrollment and MFA really is on, so falling back to
    // the error state would tell the user a lie about their account.
    program({ confirm: () => Response.json({ succeeded: true }, { status: OK }) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-error").query()).toBeNull();
  });

  it("hands off to the return url on THIS origin, not an API origin", async () => {
    // The proxy serves `/connect/**` from this origin, so prepending an API origin would drop
    // the cookie `enroll/confirm` just upgraded to full auth.
    const user = userEvent.setup();
    renderForm({ returnUrl: RETURN_URL });
    await waitForSecret();

    await submitCode(user);
    await expect.element(page.getByTestId("mfa-enroll-done")).toBeInTheDocument();
    await user.click(page.getByTestId("mfa-enroll-done"));

    const target: URL = await awaitHandoff();
    expect(relative(target)).toBe(RETURN_URL);
    expect(target.origin).toBe(globalThis.location.origin);
  });

  it("sends a user who arrived without a return url home", async () => {
    // A nullish returnUrl is a legitimate direct enrollment, not an attack, so it gets the "/"
    // fallback — only a PRESENT-but-unsafe value is refused.
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);
    await expect.element(page.getByTestId("mfa-enroll-done")).toBeInTheDocument();
    await user.click(page.getByTestId("mfa-enroll-done"));

    const target: URL = await awaitHandoff();
    expect(relative(target)).toBe("/");
  });
});

describe("MfaEnrollForm — a rejected code", () => {
  it("does not blame the code on a 400 that carries no problem body", async () => {
    // Nothing to read: the model calls a body it cannot parse `Client.UnrecognizedResponse`
    // and words it as the server's fault. The screen must not guess the code was wrong.
    program({ confirm: failWithStatus(BAD_REQUEST) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent(/something went wrong on our side/iu);
    await expect.element(error).not.toMatchTextContent(/incorrect/iu);
  });

  it("says the session is gone on Mfa.SessionMissing rather than blaming the code", async () => {
    // `Mfa.SessionMissing` is the ONLY 401 `enroll/confirm` emits, so telling this user their
    // code was invalid sends them to retype a code that can never work.
    program({ confirm: failWithoutSession(UNAUTHORIZED) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent(/signing in again/iu);
    await expect.element(error).not.toMatchTextContent(/incorrect/iu);
  });

  it("reads the model's server-fault copy on a 5xx", async () => {
    program({ confirm: failWithStatus(SERVER_ERROR) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent(/something went wrong on our side/iu);
    await expect.element(error).not.toMatchTextContent(/incorrect/iu);
  });

  it("tells the user the server is unreachable when the request never lands", async () => {
    // The transport throws before a response exists, so there is no status anywhere. Narrowing
    // is STRUCTURAL — a screen matches on the wire shape, never `instanceof ApiFailure`.
    program({
      confirm: () => {
        throw new TypeError("Failed to fetch");
      },
    });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/unable to reach the server/iu);
  });

  it("never leaks the reason phrase or a machine code into the page", async () => {
    program({ confirm: failWithBadCode() });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toBeInTheDocument();
    await expect
      .element(error)
      .not.toMatchTextContent(/Mfa\.(?:CodeInvalid|SessionMissing|UpdateFailed)/u);
    await expect.element(error).not.toMatchTextContent(/UNKNOWN|Unknown error/u);
  });

  it("leaves the form up so the user can retype the code", async () => {
    // The TOTP window rolls every 30 seconds, so the common cause of a rejected code is a
    // stale one and the next attempt succeeds.
    program({ confirm: failWithBadCode() });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect.element(page.getByTestId("mfa-enroll-error")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-submit")).toBeEnabled();
    expect(page.getByTestId("mfa-enroll-backup-codes").query()).toBeNull();
  });

  it("keeps the same secret across a retry", async () => {
    // The QR the user already scanned is bound to THIS secret. Re-enrolling behind
    // their back would silently invalidate the authenticator entry they just made.
    program({ confirm: once(failWithBadCode(), okConfirm) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);
    await expect.element(page.getByTestId("mfa-enroll-error")).toBeInTheDocument();
    await submitCode(user);

    await vi.waitFor(() => {
      expect(callsTo(CONFIRM_ENDPOINT)).toHaveLength(2);
    });
    // The SECOND attempt still carries the FIRST secret, and `enroll/totp` was hit once.
    expect(callsTo(CONFIRM_ENDPOINT)[1]?.body).toEqual({ secret: SECRET, code: CODE });
    expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
  });

  it("clears the error once a later attempt succeeds", async () => {
    program({ confirm: once(failWithBadCode(), okConfirm) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);
    await expect.element(page.getByTestId("mfa-enroll-error")).toBeInTheDocument();
    await submitCode(user);

    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
    expect(page.getByTestId("mfa-enroll-error").query()).toBeNull();
  });
});

/**
 * The code-keyed half of the copy, which the body-less fixtures above cannot reach:
 * `Mfa.UpdateFailed` and `Identity.UserNotFound` are server-side write failures, and telling
 * that user to retype a code that was already correct is a loop they cannot escape. Each code's
 * sentence comes from the catalog's `detail` or the app registry, never from this screen.
 */
describe("MfaEnrollForm — the catalog code the API sends", () => {
  it("blames the code when the API says Mfa.CodeInvalid", async () => {
    program({ confirm: failWithBadCode() });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/verification code is incorrect/iu);
  });

  it("does NOT blame the code when the write failed rather than the code", async () => {
    // The user's code was fine; the settings write fell over on the server.
    program({
      confirm: failWithCode(SERVER_ERROR, "Mfa.UpdateFailed", "The settings could not be saved."),
    });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent(/something went wrong on our side/iu);
    await expect.element(error).not.toMatchTextContent(/incorrect/iu);
  });

  it("does NOT blame the code when the user vanished mid-flow", async () => {
    // The other should-never-happen refusal: the catalog's own sentence stands.
    program({ confirm: failWithCode(NOT_FOUND, "Identity.UserNotFound", "User not found.") });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent(/user not found/iu);
    await expect.element(error).not.toMatchTextContent(/incorrect/iu);
  });

  it("names the session on Mfa.SessionMissing whatever status rides along", async () => {
    // Keyed on the CODE, not the status: a 400 with no body is worded as a server fault,
    // so only the code can yield the session sentence here.
    program({ confirm: failWithoutSession(BAD_REQUEST) });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/signing in again/iu);
  });

  it("names the expired LINK, not the session, when the token exchange is refused", async () => {
    // The user's fix is to start setup again from the app that linked them here, which a
    // generic "try again" would not tell them. The sentence is the app registry's.
    program({
      exchange: failWithCode(
        BAD_REQUEST,
        "Mfa.EnrollmentTokenInvalid",
        "The enrollment token is invalid or has expired.",
      ),
    });
    renderForm({ enrollToken: ENROLL_TOKEN });

    await expect
      .element(page.getByTestId("mfa-enroll-error"))
      .toMatchTextContent(/enrollment link has expired/iu);
    expect(callsTo(TOTP_ENDPOINT)).toHaveLength(0);
  });

  it("still never renders the machine code, whatever the API sends", async () => {
    program({
      confirm: failWithCode(SERVER_ERROR, "Mfa.UpdateFailed", "The settings could not be saved."),
    });
    const user = userEvent.setup();
    renderForm();
    await waitForSecret();

    await submitCode(user);

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toBeInTheDocument();
    await expect
      .element(error)
      .not.toMatchTextContent(
        /Mfa\.(?:CodeInvalid|SessionMissing|UpdateFailed|EnrollmentTokenInvalid)|Identity\.UserNotFound/u,
      );
  });
});

describe("MfaEnrollForm — the open-redirect guard", () => {
  it("refuses a protocol-relative return url before enrolling", async () => {
    // REFUSE to /error, do not rewrite to "/" — silently sanitizing an unsafe returnUrl
    // swallows the attempt. Refused on MOUNT: do not make a user set up a second factor for a
    // destination already decided against. The guard is the SDK's real `isSafeReturnUrl`.
    renderForm({ returnUrl: "//evil.example.com/steal" });

    await vi.waitFor(() => {
      expect(mocks.navigate).toHaveBeenCalledWith({ href: ERROR_HREF });
    });
    expect(harness.calls).toHaveLength(0);
  });

  it.each([
    ["denied", () => Response.json({ allowed: false })],
    ["malformed", () => Response.json({ allowed: "true" })],
    ["unavailable", failWithStatus(SERVER_ERROR)],
  ] as const)("blocks token exchange and enrollment when validation is %s", async (_, validate) => {
    program({ validate });
    renderForm({ returnUrl: "https://evil.example.com/steal", enrollToken: ENROLL_TOKEN });

    await vi.waitFor(() => {
      expect(mocks.navigate).toHaveBeenCalledWith({ href: ERROR_HREF });
    });
    expect(harness.calls.map((call) => call.path)).toEqual([VALIDATE_ENDPOINT]);
    expect(page.getByTestId("mfa-enroll-secret").query()).toBeNull();
  });

  it("refuses an empty-string return url", async () => {
    // `""` is present-but-unsafe, not absent — only a NULLISH value earns the "/" fallback.
    renderForm({ returnUrl: "" });

    await vi.waitFor(() => {
      expect(mocks.navigate).toHaveBeenCalledWith({ href: ERROR_HREF });
    });
    expect(harness.calls).toHaveLength(0);
  });

  it("does not refuse a missing return url", async () => {
    // A direct/non-OIDC enrollment is legitimate and must proceed.
    renderForm();

    await vi.waitFor(() => {
      expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
    });
    expect(mocks.navigate).not.toHaveBeenCalledWith({ href: ERROR_HREF });
  });

  it("enrolls normally behind a safe return url", async () => {
    renderForm({ returnUrl: RETURN_URL });

    await waitForSecret();
    expect(mocks.navigate).not.toHaveBeenCalledWith({ href: ERROR_HREF });
  });
});

describe("MfaEnrollForm — the relay is gone", () => {
  it("enrolls exactly once per mount", async () => {
    // A second call mints a SECOND secret and invalidates the QR the user has already
    // scanned, so this is what a stray effect dependency would break.
    renderForm();

    await waitForSecret();
    expect(callsTo(TOTP_ENDPOINT)).toHaveLength(1);
  });

  it("exchanges the enrollment token exactly once per mount", async () => {
    // The token is single-purpose and short-lived; a second exchange is a wasted round trip.
    renderForm({ enrollToken: ENROLL_TOKEN });

    await waitForSecret();
    expect(callsTo(EXCHANGE_ENDPOINT)).toHaveLength(1);
  });
});

/**
 * Rendered through a real memory router rather than by poking at `Route.options.component`:
 * the criteria under test — returnUrl and enrollToken read off the query string — only exist
 * once a router has parsed a URL.
 */
function renderRouteAt(url: string) {
  return renderWithWallow(null, {
    harness,
    path: url,
    routes: [{ path: "/mfa/enroll", route: mfaEnrollRoute }],
  });
}

describe("/mfa/enroll route", () => {
  it("renders the real screen in place of the pre-registration placeholder", async () => {
    renderRouteAt("/mfa/enroll");

    await expect.element(page.getByTestId("mfa-enroll-secret")).toBeInTheDocument();
    expect(page.getByTestId("route-placeholder").query()).toBeNull();
  });

  it("threads the returnUrl from the query string into the hand-off", async () => {
    const user = userEvent.setup();
    renderRouteAt(`/mfa/enroll?returnUrl=${encodeURIComponent(RETURN_URL)}`);
    await waitForSecret();

    await submitCode(user);
    await expect.element(page.getByTestId("mfa-enroll-done")).toBeInTheDocument();
    await user.click(page.getByTestId("mfa-enroll-done"));

    const target: URL = await awaitHandoff();
    expect(relative(target)).toBe(RETURN_URL);
  });

  it.each(["returnUrl=/first&returnUrl=/second", "client_id=first&client_id=second", "client_id="])(
    "refuses ambiguous enrollment parameters before any request for %s",
    async (search) => {
      renderRouteAt(`/mfa/enroll?${search}`);
      await vi.waitFor(() => expect(mocks.navigate).toHaveBeenCalledWith({ href: ERROR_HREF }));
      expect(harness.calls).toHaveLength(0);
    },
  );

  it.each(["client-a", undefined])(
    "waits for approval, enrolls with just the partial cookie and resumes external login for %s",
    async (clientId) => {
      const user = userEvent.setup();
      const verdict = Promise.withResolvers<Response>();
      program({ validate: () => verdict.promise });
      const params = new URLSearchParams({ returnUrl: EXTERNAL_URL });
      if (clientId) {
        params.set("client_id", clientId);
      }
      renderRouteAt(`/mfa/enroll?${params.toString()}`);

      await vi.waitFor(() => expect(callsTo(VALIDATE_ENDPOINT)).toHaveLength(1));
      const probe = new URL(callsTo(VALIDATE_ENDPOINT)[0]!.url).searchParams;
      expect(probe.get("uri")).toBe(EXTERNAL_URL);
      expect(probe.get("clientId")).toBe(clientId ?? null);
      expect(harness.calls).toHaveLength(1);
      expect(page.getByTestId("mfa-enroll-begin-setup").query()).toBeNull();
      expect(page.getByTestId("mfa-enroll-secret").query()).toBeNull();

      verdict.resolve(Response.json({ allowed: true }));
      await waitForSecret();
      await submitCode(user);
      await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
      expect(harness.calls.map((call) => call.path)).toEqual([
        VALIDATE_ENDPOINT,
        TOTP_ENDPOINT,
        CONFIRM_ENDPOINT,
      ]);
      expect(callsTo(CONFIRM_ENDPOINT)[0]?.body).toEqual({ secret: SECRET, code: CODE });
      await user.click(page.getByTestId("mfa-enroll-done"));
      const target = await awaitHandoff();
      expect(target.href).toBe(EXTERNAL_URL);
    },
  );

  it("threads the enrollToken from the query string into the exchange", async () => {
    // The settings-triggered flow: the Web app links here with `?enrollToken=…`.
    renderRouteAt(`/mfa/enroll?enrollToken=${ENROLL_TOKEN}`);

    await vi.waitFor(() => {
      expect(callsTo(EXCHANGE_ENDPOINT)).toHaveLength(1);
    });
    expect(new URL(callsTo(EXCHANGE_ENDPOINT)[0]?.url ?? "").searchParams.get("token")).toBe(
      ENROLL_TOKEN,
    );
  });

  it("renders a bare /mfa/enroll with no query string at all", async () => {
    // Both params are optional — a user sent here mid-login carries neither, and
    // `validateSearch` must not throw at them.
    renderRouteAt("/mfa/enroll");

    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
    expect(callsTo(EXCHANGE_ENDPOINT)).toHaveLength(0);
  });
});
