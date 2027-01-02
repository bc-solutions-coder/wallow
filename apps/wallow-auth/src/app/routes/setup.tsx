import { createFileRoute, redirect } from "@tanstack/react-router";
import type { ReactElement } from "react";

import { AuthLayout } from "@shared/components/auth-layout";
import { ensureSetupStatus, SetupForm, type SetupStatus } from "@features/setup";

/**
 * First run has no client or return URL. Redirect to sign-in only when the
 * installation is complete. On a status outage leave the form available so
 * the operator can see and retry any failure.
 */
function SetupRoute(): ReactElement {
  const { seededOrganizationName } = Route.useRouteContext();

  return (
    <AuthLayout>
      <SetupForm seededOrganizationName={seededOrganizationName} />
    </AuthLayout>
  );
}

export const Route = createFileRoute("/setup")({
  beforeLoad: async ({ context }) => {
    const status: SetupStatus | null = await ensureSetupStatus({
      queryClient: context.queryClient,
      client: context.sdk.client,
    });

    if (status?.setupRequired === false) {
      throw redirect({ to: "/login" });
    }

    // Display the existing tenant as read-only when the API offers one.
    return { seededOrganizationName: status?.seededOrganizationName };
  },
  component: SetupRoute,
});
