import { createSdkHarness, type SdkHarness } from "@bc-solutions-coder/testing/sdk-harness";
import { renderWithWallow } from "@bc-solutions-coder/testing/render-with-wallow";
import { FailureMessagesProvider } from "@bc-solutions-coder/ui";
import type { ReactElement } from "react";
import { page, userEvent } from "vitest/browser";
import { beforeEach, describe, expect, it, vi } from "vitest";

import { expectSwept } from "@bc-solutions-coder/testing/invalidation";
import { mfaGetStatusQueryKey } from "../api";
import { failureMessages } from "@shared/lib/failure-messages";
import { MfaEnrollFlow } from "./MfaEnrollFlow";

/** The transport backing each render, rebuilt per test. */
let harness: SdkHarness;

/** The app registry the root mounts, so a raw MFA code resolves to its sentence. */
function withRegistry(tree: ReactElement): ReactElement {
  return <FailureMessagesProvider registry={failureMessages}>{tree}</FailureMessagesProvider>;
}

/**
 * The MFA enroll step machine: setup -> verify (secret + QR + code) -> done
 * (backup codes revealed ONCE).
 *
 * The confirm sweep targets the status OPERATION, not its `Identity` tag, which
 * spans the whole identity module. The MFA controller answers RFC 7807 problems,
 * thrown on any non-2xx; the app registry's sentence for the `code` wins over
 * the catalog's `detail`, which is why every fixture carries one.
 */

/** A refusal as the controller writes it: the catalog code and its own detail. */
function problem(status: number, code: string) {
  return {
    type: "about:blank",
    title: "Unknown error",
    status,
    code,
    detail: "The catalog's own sentence.",
  };
}

const ENROLL_RESPONSE = {
  secret: "JBSWY3DPEHPK3PXP",
  qrUri: "otpauth://totp/Wallow:ada@lovelace.io?secret=JBSWY3DPEHPK3PXP&issuer=Wallow",
};

const CONFIRM_SUCCESS = {
  succeeded: true,
  backupCodes: ["aaaa-1111", "bbbb-2222", "cccc-3333"],
};

const TOTP_PATH = "/api/v1/identity/mfa/enroll/totp";
const CONFIRM_PATH = "/api/v1/identity/mfa/enroll/confirm";

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body ?? null), {
    status,
    headers: { "content-type": "application/json" },
  });
}

/**
 * Program the enroll seam: `enrollTotp` always resolves the one-time secret + QR;
 * the confirm step returns `confirmBody` at `confirmStatus` (default 200) so a
 * begin -> confirm sequence over the single shared responder plays each step
 * independently.
 */
function programFlow(confirmBody: unknown = CONFIRM_SUCCESS, confirmStatus = 200) {
  harness.respond((call) => {
    if (call.path === TOTP_PATH) {
      return json(ENROLL_RESPONSE);
    }
    if (call.path === CONFIRM_PATH) {
      return json(confirmBody, confirmStatus);
    }
    return json({});
  });
}

/** Drive the flow from the initial setup CTA to the revealed secret. */
async function beginEnrollment() {
  await userEvent.click(page.getByTestId("mfa-enroll-begin-setup"));
  await expect.element(page.getByTestId("mfa-enroll-secret")).toBeInTheDocument();
}

describe("MfaEnrollFlow", () => {
  beforeEach(() => {
    harness = createSdkHarness();
  });

  it("renders the begin-setup CTA and the always-visible cancel affordance initially", async () => {
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await expect.element(page.getByTestId("mfa-enroll-begin-setup")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-cancel")).toBeInTheDocument();
  });

  it("does NOT show the secret, QR, code input, or backup codes before setup begins", async () => {
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await expect.element(page.getByTestId("mfa-enroll-secret")).not.toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-qr")).not.toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-code")).not.toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-submit")).not.toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).not.toBeInTheDocument();
  });

  it("clicking begin-setup calls enrollTotp and reveals the secret, QR, code input, and submit", async () => {
    programFlow();
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();

    const totpCall = harness.calls.find((c) => c.method === "POST" && c.path === TOTP_PATH);
    expect(totpCall).toBeDefined();
    await expect
      .element(page.getByTestId("mfa-enroll-secret"))
      .toMatchTextContent("JBSWY3DPEHPK3PXP");
    await expect.element(page.getByTestId("mfa-enroll-qr")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-code")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-submit")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-begin-setup")).not.toBeInTheDocument();
  });

  it("submitting the code calls confirmEnroll with the enrolled secret and the entered code", async () => {
    programFlow();
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "123456");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    await vi.waitFor(() => {
      const confirmCall = harness.calls.find((c) => c.method === "POST" && c.path === CONFIRM_PATH);
      expect(confirmCall).toBeDefined();
      expect(confirmCall?.body).toEqual({ secret: "JBSWY3DPEHPK3PXP", code: "123456" });
    });
  });

  it("reveals the one-time backup codes (one child per code) after a successful confirm", async () => {
    programFlow();
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "123456");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    const codes = page.getByTestId("mfa-enroll-backup-codes");
    await expect.element(codes).toMatchTextContent("aaaa-1111");
    await expect.element(codes).toMatchTextContent("bbbb-2222");
    await expect.element(codes).toMatchTextContent("cccc-3333");
    await expect.element(page.getByTestId("mfa-enroll-secret")).not.toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-code")).not.toBeInTheDocument();
  });

  it("sweeps the MFA status query after a successful confirm so the card flips to Enabled", async () => {
    programFlow();
    const { queryClient } = renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });
    const invalidateSpy = vi.spyOn(queryClient, "invalidateQueries");

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "123456");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    await expectSwept(invalidateSpy, mfaGetStatusQueryKey());
  });

  it("fires onDone when the Done action is clicked after the backup codes are shown", async () => {
    const onDone = vi.fn();
    programFlow();
    renderWithWallow(<MfaEnrollFlow onDone={onDone} />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "123456");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).toBeInTheDocument();
    await userEvent.click(page.getByTestId("mfa-enroll-done"));

    expect(onDone).toHaveBeenCalledTimes(1);
  });

  it("fires onCancel when the cancel affordance is clicked", async () => {
    const onCancel = vi.fn();
    renderWithWallow(<MfaEnrollFlow onCancel={onCancel} />, { harness, wrap: withRegistry });

    await userEvent.click(page.getByTestId("mfa-enroll-cancel"));

    expect(onCancel).toHaveBeenCalledTimes(1);
  });

  it("surfaces the registry's sentence in mfa-enroll-error when enrollTotp answers Mfa.SessionMissing", async () => {
    // The thrown shape from EnrollTotp's Unauthorized branch.
    harness.respond((call) =>
      call.path === TOTP_PATH ? json(problem(401, "Mfa.SessionMissing"), 401) : json({}),
    );
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await userEvent.click(page.getByTestId("mfa-enroll-begin-setup"));

    const error = page.getByTestId("mfa-enroll-error");
    await expect
      .element(error)
      .toMatchTextContent("Your session has expired. Please sign in again.");
    await expect.element(page.getByTestId("mfa-enroll-secret")).not.toBeInTheDocument();
  });

  it("surfaces the registry's sentence in mfa-enroll-error when confirm answers Mfa.SessionMissing", async () => {
    // ConfirmEnrollment's Unauthorized branch is a 401 that the client THROWS.
    programFlow(problem(401, "Mfa.SessionMissing"), 401);
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "000000");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    const error = page.getByTestId("mfa-enroll-error");
    await expect
      .element(error)
      .toMatchTextContent("Your session has expired. Please sign in again.");
    await expect.element(error).not.toMatchTextContent("That verification code is not valid.");
    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).not.toBeInTheDocument();
  });

  it("maps a rejected confirm Mfa.CodeInvalid to the verification-code message", async () => {
    // Mfa.CodeInvalid is a 400 in production, so it arrives via onError (thrown).
    programFlow(problem(400, "Mfa.CodeInvalid"), 400);
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "000000");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    const error = page.getByTestId("mfa-enroll-error");
    await expect.element(error).toMatchTextContent("That verification code is not valid.");
    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).not.toBeInTheDocument();
  });

  it("shows an error and does NOT reveal backup codes for any other rejection", async () => {
    // A server-side write failure is not a wrong code: it still has to surface
    // something, and must never reveal codes. `Mfa.UpdateFailed` is that case.
    programFlow(problem(500, "Mfa.UpdateFailed"), 500);
    renderWithWallow(<MfaEnrollFlow />, { harness, wrap: withRegistry });

    await beginEnrollment();
    await userEvent.type(page.getByTestId("mfa-enroll-code"), "999999");
    await userEvent.click(page.getByTestId("mfa-enroll-submit"));

    await expect.element(page.getByTestId("mfa-enroll-error")).toBeInTheDocument();
    await expect.element(page.getByTestId("mfa-enroll-backup-codes")).not.toBeInTheDocument();
  });
});
