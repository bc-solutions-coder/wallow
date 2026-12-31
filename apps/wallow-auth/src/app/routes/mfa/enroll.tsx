import { createFileRoute } from "@tanstack/react-router";

import { AuthLayout } from "@shared/components/auth-layout";
import { useTransactionBranding } from "@shared/hooks/use-transaction-branding";
import { MfaEnrollForm } from "@features/mfa-enroll";

/** Password, external-provider and settings flows all reach this route. */
interface MfaEnrollSearch {
  readonly returnUrl?: string;
  readonly client_id?: string;
  readonly enrollToken?: string;
}

function validateSearch(search: Record<string, unknown>): MfaEnrollSearch {
  // An ambiguous redirect or client must not fall back to an unscoped flow.
  // The guard rejects an explicit empty destination before starting enrollment.
  if (
    (search.returnUrl !== undefined && typeof search.returnUrl !== "string") ||
    (search.client_id !== undefined &&
      (typeof search.client_id !== "string" || search.client_id.trim() === ""))
  ) {
    return { returnUrl: "" };
  }
  return {
    returnUrl: typeof search.returnUrl === "string" ? search.returnUrl : undefined,
    client_id: typeof search.client_id === "string" ? search.client_id : undefined,
    enrollToken: typeof search.enrollToken === "string" ? search.enrollToken : undefined,
  };
}

function MfaEnrollRoute() {
  const { returnUrl, client_id: clientId, enrollToken } = Route.useSearch();
  const transaction = useTransactionBranding();

  return (
    <AuthLayout branding={transaction?.branding} organizationName={transaction?.organizationName}>
      <MfaEnrollForm returnUrl={returnUrl} clientId={clientId} enrollToken={enrollToken} />
    </AuthLayout>
  );
}

export const Route = createFileRoute("/mfa/enroll")({
  validateSearch,
  component: MfaEnrollRoute,
});
