import { loginRedirect } from "@bc-solutions-coder/sdk";
import { PageContainer, PageHeader } from "@bc-solutions-coder/ui";
import { createFileRoute, redirect, useMatch } from "@tanstack/react-router";

import {
  CreateInquiryForm,
  inquiryPages,
  readInquiryScope,
  InquiryList,
} from "@features/inquiries";

function InquiriesIndexPage() {
  const scope = useMatch({ from: "/dashboard/inquiries/", shouldThrow: false })?.loaderData;
  return (
    <PageContainer data-testid="dashboard-inquiries" className="space-y-8">
      <PageHeader data-testid="inquiries-header" title="Inquiries" />
      {scope && <InquiryList scope={scope} />}
      <CreateInquiryForm />
    </PageContainer>
  );
}

export const Route = createFileRoute("/dashboard/inquiries/")({
  loader: async ({ context }) => {
    const scope = await readInquiryScope(context.sdk.client);
    if (!scope) {
      throw redirect(loginRedirect("/dashboard/inquiries"));
    }
    await context.queryClient.ensureInfiniteQueryData(inquiryPages(context.sdk.client, scope));
    return scope;
  },
  component: InquiriesIndexPage,
});
