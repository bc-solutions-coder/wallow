import { AppForm, SubmitButton, useAppForm } from "@bc-solutions-coder/forms";
import { useMutation, useQueryClient } from "@bc-solutions-coder/query";
import { MutedText, NoticeBanner, Text } from "@bc-solutions-coder/ui";
import { useRouteContext } from "@tanstack/react-router";
import { type ReactNode, useEffect, useRef, useState } from "react";
import { z } from "zod";
import { accountSendMagicLinkMutation, accountVerifyMagicLinkOptions } from "../api";
import { GENERIC_MESSAGE } from "../auth-result";
import {
  BLANK_EMAIL_MESSAGE,
  MAGIC_LINK_SENT_MESSAGE,
  magicLinkWasSent,
} from "../magic-link-result";
import { LOGIN_MUTATION_KEY, type LoginPanelProps } from "../panel";
import { PasswordlessStep } from "./PasswordlessStep";

/**
 * The MAGIC-LINK tab of the login screen (Wallow-vec7.3.12 / 2.8b), ported from the
 * oracle's `_activeTab == LoginTab.MagicLink` branch, its `HandleSendMagicLink` and
 * its `HandleVerifyMagicLink` (`api/src/Wallow.Auth/Components/Pages/Login.razor`
 * :105-137, :368-400, :402-430).
 *
 * Per the contract Wallow-vec7.3.11 left on the bead, this panel owns ONLY what the
 * oracle keeps per-tab — its own field, its own mutations, its own guard copy — and
 * NEVER navigates or words a rejection (that goes up through `onFailure`). On a verify response it calls `onAuthResult` with the RAW body
 * and stops: the shell's single `authDispositionOf` (`../auth-result`) owns the MFA
 * branches, the open-redirect guard and the ticket exchange. Three panels
 * re-deriving that table would be three chances to disagree about where a
 * half-authenticated user lands.
 *
 * Testids come verbatim from the oracle: `login-magic-link-email`,
 * `login-magic-link-submit`, `login-magic-link-sent`. Errors go to the shell's ONE
 * shared `login-error` banner via `onError` (guards) and `onFailure` (rejections).
 *
 * ── THE TWO HALVES OF THIS TAB ───────────────────────────────────────────────
 *
 * SEND: the user types an address and the API emails them a link. `returnUrl` and
 *   `client_id` ride along so `MagicLinkRequestedNotificationHandler.cs:21-31` can
 *   put them back on the emailed link and land the user in the OIDC flow they left.
 *
 * VERIFY: the user clicks that link, arrives at `/login?magicLinkToken=…`, and the
 *   token is redeemed ON LOAD — the oracle's `OnInitializedAsync` (:255-259), which
 *   also forces the tab. There is no button: the user already clicked it, in their
 *   inbox.
 *
 * ── WHY SEND IS A MUTATION AND VERIFY IS NOT (Wallow-x4qn.9.3) ────────────────
 *
 * `GET /passwordless/magic-link/verify` is a READ to the code generator, so
 * `@bc-solutions-coder/sdk/query` emits `accountVerifyMagicLinkOptions` and NO
 * `accountVerifyMagicLinkMutation`. Rather than hand-roll a wrapper back — the shape
 * this bead deletes everywhere else — the redemption runs through the query client
 * (`fetchQuery`), which is also the app's rule for reads. Two consequences the effect
 * below is written around: the response lands in the CACHE (so it must never be
 * served stale — see the latch note), and a failure REJECTS rather than arriving at
 * an `onError` callback (so the rejection is caught explicitly).
 *
 * ── WHY `returnUrl`/`clientId` ARE PROPS AND NOT IN `LoginPanelProps` ────────
 *
 * `SendMagicLinkRequest` carries them (`{ email, returnUrl?, clientId? }`) but
 * `SendOtpRequest` is `{ email }` alone, so they are THIS panel's inputs, not every
 * panel's. `../panel` stays the minimal contract all three tabs share.
 */

/**
 * RULE-FREE on purpose. The send form takes the plain-`onSubmit` escape hatch
 * rather than handing `useAppForm` the generated mutation: both the blank-email
 * guard and a rejection report into the SHELL's banner, which the `mutation`
 * option could not do — it would keep the failure on this form. The schema is
 * here for the value type alone.
 */
const sendSchema = z.object({ email: z.string() });

type SendValues = z.infer<typeof sendSchema>;

const NO_EMAIL: SendValues = { email: "" };

/**
 * The oracle's `_magicLinkSent` success `BbAlert`, which REPLACES the form: the
 * link is in the user's inbox, and a form still on screen invites a second send
 * the rate limiter will refuse.
 *
 * The copy is a CONSTANT and names neither the address nor the backend's answer.
 * The API returns the identical `200 { succeeded: true }` for an address with no
 * account (`PasswordlessService.cs:63-67`) precisely so this screen cannot be used
 * to enumerate users; the confirmation is the artefact both outcomes share and it
 * stays byte-identical (bd memory `anti-enumeration-pattern-for-endpoints-that-must-not`).
 */
function SentAlert() {
  return (
    <NoticeBanner role="status" tabIndex={-1} data-testid="login-magic-link-sent">
      <Text as="p" variant="bodySm">
        {MAGIC_LINK_SENT_MESSAGE}
      </Text>
    </NoticeBanner>
  );
}

export interface MagicLinkLoginFormProps extends LoginPanelProps {
  /**
   * The oracle's `[SupplyParameterFromQuery(Name = "magicLinkToken")]`, threaded
   * down by the route. Present ONLY when the user arrived from the emailed link.
   */
  readonly token?: string;
  readonly onVerified?: () => void;
  /** Cargo for the send, so the emailed link can resume this OIDC flow. */
  readonly returnUrl?: string;
  /** Cargo for the send, alongside `returnUrl`. */
  readonly clientId?: string;
}

export function MagicLinkLoginForm({
  token,
  onVerified,
  returnUrl,
  clientId,
  onAuthResult,
  onError,
  onFailure,
}: MagicLinkLoginFormProps): ReactNode {
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();
  const [sent, setSent] = useState(false);
  const [verifying, setVerifying] = useState(Boolean(token));
  /**
   * The oracle verifies ONCE, in `OnInitializedAsync`. A magic-link token is
   * ONE-TIME USE (`PasswordlessService.cs:117` deletes the Redis key on redemption),
   * so a second redemption can only ever fail — and would paint "this link has
   * expired" over a sign-in that just succeeded.
   *
   * A `useRef` latch, NOT effect-dep correctness: a failed verify sets the shell's
   * banner, which re-renders this panel with fresh `onAuthResult`/`onError`
   * identities, and React StrictMode double-invokes effects in dev for good measure
   * (bd memory `exactly-once-server-mutations-in-react-need-a-ref-not-just-deps`).
   * KNOWN TRADEOFF, per that memory: the ref masks a stray-dep regression, so the
   * "exactly once" test binds the OUTCOME, not the mechanism.
   *
   * The latch survives the move to `fetchQuery` and is MORE load-bearing there:
   * `queryClient` is stable across renders where the old mutation object was not,
   * which makes the effect merely LOOK dep-safe.
   */
  const verifyStartedRef = useRef(false);

  const sendMutation = useMutation({
    ...accountSendMagicLinkMutation({ client: sdk.client }),
    mutationKey: LOGIN_MUTATION_KEY,
  });

  useEffect(() => {
    // The latch, READ FIRST. The failure arm sets the shell's banner, which
    // re-renders this panel with fresh callback identities — so without this the
    // effect re-fires, redeeming a one-time token that Redis has already deleted.
    if (verifyStartedRef.current) {
      return;
    }

    // `IsNullOrEmpty(MagicLinkToken)` parity: `""` is not nullish, and redeeming it
    // would spend a request to be told the format is invalid. Checked BEFORE the
    // latch is set, so a token arriving later is still redeemed once.
    if (token === undefined || token === "") {
      return;
    }

    verifyStartedRef.current = true;
    // The oracle's `_errorMessage = null` at the top of `HandleVerifyMagicLink`.
    onError(null);

    // No `rememberMe`: the oracle passes none, and the endpoint defaults it false
    // (AccountController.cs:840). A link mailed to an inbox is not a "trust this
    // device" signal. No `staleTime`/`initialData` either — see the header: a
    // replayed cache entry would hand back a `signInTicket` for a redemption that
    // never happened.
    void queryClient
      .fetchQuery(accountVerifyMagicLinkOptions({ client: sdk.client, query: { token } }))
      .then(
        // The RAW body goes up. Resolution is not, on its own, a destination: the
        // shell narrows it and decides (see `../panel`).
        onAuthResult,
        // A rejection, NOT an `onError` option: `fetchQuery` throws where
        // `mutate()` routed failure to a callback, and an uncaught rejection here
        // would leave the banner empty over a dead form.
        onFailure,
      )
      .finally(() => {
        setVerifying(false);
        onVerified?.();
      });
  }, [token, onAuthResult, onError, onFailure, queryClient, sdk, onVerified]);

  const form = useAppForm<SendValues>({
    schema: sendSchema,
    defaultValues: NO_EMAIL,
    onSubmit: async (values: SendValues): Promise<void> => {
      // The oracle's `IsNullOrWhiteSpace(_email)` guard — WHITEspace, so "   " is
      // blank. A blank send cannot succeed and would spend rate-limit allowance.
      if (values.email.trim() === "") {
        onError(BLANK_EMAIL_MESSAGE);
        return;
      }

      // The oracle's `_errorMessage = null` at the top of `HandleSendMagicLink`: a
      // stale banner hanging over an in-flight retry is a lie. Cleared HERE rather
      // than at the top of the callback, so the guard's own message survives the
      // submit that produced it.
      onError(null);

      let body: unknown;

      try {
        // The generated artifact's REQUEST object, not a bare body: `returnUrl` and
        // `clientId` ride along so the emailed link can resume this OIDC flow.
        body = await sendMutation.mutateAsync({
          body: { email: values.email, returnUrl, clientId },
        });
      } catch (error: unknown) {
        // The form deliberately stays up — the user's address may simply have been
        // mistyped, and they need somewhere to fix it.
        onFailure(error);
        return;
      }

      if (!magicLinkWasSent(body)) {
        // Fail closed: a body this screen cannot read is not a sent link, and
        // sending the user to watch an empty inbox is worse than an error.
        onError(GENERIC_MESSAGE);
        return;
      }

      setSent(true);
    },
  });

  if (verifying) {
    return <MutedText role="status">Verifying sign-in link…</MutedText>;
  }
  const requestForm = (
    <AppForm form={form} testIdPrefix="login-magic-link" className="space-y-4">
      <form.AppField name="email">
        {(field) => <field.TextField label="Email" type="email" placeholder="name@example.com" />}
      </form.AppField>
      {/* The oracle's `Loading`/`Disabled="_isSubmitting"`. One click, one link: a
          double send spends the address's rate-limit allowance, and the refusal it
          earns is a worse experience than a disabled button. */}
      <SubmitButton pendingLabel="Sending...">Send link</SubmitButton>
    </AppForm>
  );
  return (
    <PasswordlessStep
      sent={sent}
      restartLabel="Change email or request another link"
      onRestart={() => {
        onError(null);
        setSent(false);
      }}
    >
      {sent ? <SentAlert /> : requestForm}
    </PasswordlessStep>
  );
}
