import { AppForm, FormError, SubmitButton, useAppForm } from "@bc-solutions-coder/forms";
import { useQueryClient } from "@bc-solutions-coder/query";
import { loginRedirect } from "@bc-solutions-coder/sdk";
import { Card, CardTitle, MutedText, QuietLink } from "@bc-solutions-coder/ui";
import { useHydrated, useRouteContext } from "@tanstack/react-router";
import { useState } from "react";
import { z } from "zod";

import {
  meGetOrganizationsQueryKey,
  organizationsCreateMutation,
  queriesForOperation,
  queriesWithTag,
} from "../api";
import { normalizeDomain, validOptionalDomain } from "./organization-domain";

const createOrganizationSchema = z.object({
  name: z.string().trim().min(1, "Name is required"),
  domain: z
    .string()
    .refine(
      validOptionalDomain,
      "Enter a domain such as example.com without a scheme, port or path.",
    ),
});

export function CreateOrganizationForm() {
  // The dashboard shell can hydrate first. Enable edits only after this route
  // has attached the controlled fields or the first value can vanish on blur.
  const hydrated = useHydrated();
  return (
    <Card className="mt-8">
      <CardTitle data-testid="organization-create-heading">Create Organization</CardTitle>
      <fieldset className="contents" disabled={!hydrated} role="presentation">
        <CreateOrganizationFormFields />
      </fieldset>
    </Card>
  );
}

/**
 * The form body, split out so the `Card` surface stays a shallow wrapper.
 */
function CreateOrganizationFormFields() {
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();

  const [created, setCreated] = useState<{ id: string; name: string }>();

  const form = useAppForm({
    schema: createOrganizationSchema,
    defaultValues: { name: "", domain: "" },
    mutation: organizationsCreateMutation({ client: sdk.client }),
    toVariables: (values) => ({
      body: { name: values.name.trim(), domain: normalizeDomain(values.domain) || null },
    }),
    onSuccess: (result) => {
      void queryClient.invalidateQueries(queriesWithTag("Organizations"));
      void queryClient.invalidateQueries(queriesForOperation(meGetOrganizationsQueryKey()));
      setCreated({ id: result.organizationId, name: form.state.values.name.trim() });
      form.reset();
    },
    fallbackError: "Could not create the organization.",
  });

  return (
    // `space-y-6`, not the shell's default `space-y-5` — this card's rhythm is
    // pinned by `CreateOrganizationForm.restyle.test.tsx`.
    <AppForm form={form} testIdPrefix="organization-create" className="space-y-6">
      <form.AppField name="name">
        {(field) => <field.TextField label="Name" testId="organization-name" />}
      </form.AppField>

      <form.AppField name="domain">
        {(field) => <field.TextField label="Domain" optional placeholder="example.com" />}
      </form.AppField>
      <MutedText className="block">
        For display only. This does not verify ownership or grant access.
      </MutedText>

      <FormError />

      <SubmitButton>Create organization</SubmitButton>
      {created?.id ? (
        <div role="status" className="break-words">
          Created {created.name}.{" "}
          <QuietLink href={loginRedirect("/dashboard", { organization: created.id }).href}>
            Switch to {created.name}
          </QuietLink>
        </div>
      ) : null}
    </AppForm>
  );
}
