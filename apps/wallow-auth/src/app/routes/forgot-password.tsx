import { createFileRoute } from "@tanstack/react-router";

import { AuthLayout } from "@shared/components/auth-layout";
import { useTransactionBranding } from "@shared/hooks/use-transaction-branding";
import { ForgotPasswordForm } from "@features/forgot-password";

/**
 * The `/forgot-password` route (Wallow-vec7.3.1).
 *
 * The path was pre-registered against a placeholder by Wallow-vec7.3.16 and is
 * the contract: `src/router.tsx` already binds it, so this task replaced the
 * placeholder component here and left the router untouched.
 *
 * `AuthLayout` supplies the branded chrome every auth page renders inside,
 * wearing the requesting client's branding when the visit sits inside an
 * authorize transaction. The footer preserves its return URL on cancellation.
 */
function ForgotPasswordRoute() {
  const { returnUrl } = Route.useSearch();
  const transaction = useTransactionBranding();

  return (
    <AuthLayout branding={transaction?.branding} organizationName={transaction?.organizationName}>
      <ForgotPasswordForm returnUrl={returnUrl} />
    </AuthLayout>
  );
}

export const Route = createFileRoute("/forgot-password")({
  validateSearch: (search: Record<string, unknown>): { returnUrl?: string } => ({
    returnUrl: typeof search.returnUrl === "string" ? search.returnUrl : undefined,
  }),
  component: ForgotPasswordRoute,
});
