/**
 * The organizations the signed-in caller belongs to (Wallow-yp3e.7), with a way
 * to switch into one and a way to leave one. Drives
 * `useQuery(meGetOrganizationsOptions({ client }))` — ambient caller, no orgId
 * prop, same shape as `InvitationList`'s ambient tenant.
 * `MeController.GetOrganizations` asks for no permission and answers an
 * org-less token, so this is the one organizations screen every signed-in
 * member can reach regardless of role — and it is the organization picker:
 * there is none on the auth host.
 *
 * Switching is a full-document link built by the SDK's `loginRedirect` with the
 * `organization` hint: `/bff/login` re-authorizes silently against the SSO
 * cookie and the IdP scopes the new session to that organization. A link, not
 * a handler — `/bff/login` is a BFF endpoint outside the route tree, and the
 * SDK's imperative `login()` is banned for exactly that reason.
 *
 * Leaving is destructive and irreversible from a member's side, so it goes
 * through `AlertDialog` rather than a bare button, mirroring the catalog's own
 * `DeleteAlert` example. `AlertDialog.Close` always closes the popup on click
 * regardless of what its `onClick` does asynchronously, so a failed leave
 * cannot keep the dialog open to show its own error: the sole-owner refusal
 * (422 `Identity.LastOwner`) renders as a page-level `FailureBanner` once the
 * popup has already closed, and the membership stays in the list — never a
 * silent failure. The screen owns that surface, so the mutation is marked
 * handled and the toast stays out of it.
 */
import { handledFailure, useMutation, useQuery, useQueryClient } from "@bc-solutions-coder/query";
import { loginRedirect, type MyOrganizationDto } from "@bc-solutions-coder/sdk";
import {
  AlertDialog,
  Badge,
  EmptyState,
  FailureBanner,
  Input,
  ListCard,
  ListRow,
  MutedText,
  QuietLink,
  Text,
} from "@bc-solutions-coder/ui";
import { useState } from "react";
import { useHydrated, useRouteContext } from "@tanstack/react-router";

import {
  meGetOrganizationsOptions,
  meGetOrganizationsQueryKey,
  organizationsLeaveMutation,
  queriesForOperation,
} from "../api";
import { CreateOrganizationForm } from "./CreateOrganizationForm";

/** Where a switch lands: the dashboard, whose gate re-reads the new session's user. */
const SWITCH_RETURN_TO = "/dashboard";

/**
 * The confirm/cancel footer, extracted so the popup body below stays under
 * `jsx-max-depth`. `onLeave` fires from the confirm `Close`'s `onClick`, which
 * Base UI runs before it unmounts the popup — the mutation is in flight the
 * instant the dialog is gone, not after.
 */
function LeaveOrganizationActions(props: { onLeave: () => void }) {
  const { onLeave } = props;
  return (
    <div className="mt-6 flex justify-end gap-2">
      <AlertDialog.Close data-testid="my-organization-leave-cancel">Cancel</AlertDialog.Close>
      <AlertDialog.Close
        data-testid="my-organization-leave-confirm"
        variant="destructive"
        onClick={onLeave}
      >
        Leave organization
      </AlertDialog.Close>
    </div>
  );
}

/** The alert's title, description and footer — its own component for the same reason. */
function LeaveOrganizationPopup(props: { org: MyOrganizationDto; onLeave: () => void }) {
  const { org, onLeave } = props;
  return (
    <AlertDialog.Popup>
      <AlertDialog.Title data-testid="my-organization-leave-title">
        Leave {org.name} ({org.slug})?
      </AlertDialog.Title>
      <AlertDialog.Description data-testid="my-organization-leave-description">
        You will lose access to {org.name} and its resources. This cannot be undone.
      </AlertDialog.Description>
      <LeaveOrganizationActions onLeave={onLeave} />
    </AlertDialog.Popup>
  );
}

/** The per-row leave control: a trigger plus its confirmation alert. */
function LeaveOrganizationAlert(props: {
  pending: boolean;
  org: MyOrganizationDto;
  onLeave: () => void;
}) {
  const { org, onLeave } = props;
  return (
    <AlertDialog.Root>
      <AlertDialog.Trigger
        disabled={props.pending}
        aria-label={`Leave ${org.name} (${org.slug})`}
        data-testid="my-organization-leave"
      >
        Leave
      </AlertDialog.Trigger>
      <AlertDialog.Portal>
        <AlertDialog.Backdrop />
        <LeaveOrganizationPopup org={org} onLeave={onLeave} />
      </AlertDialog.Portal>
    </AlertDialog.Root>
  );
}

/** A single membership row (extracted to keep the list's JSX nesting shallow). */
function MyOrganizationRow(props: {
  pending: boolean;
  org: MyOrganizationDto;
  onLeave: (orgId: string) => void;
}) {
  const { org, onLeave } = props;
  return (
    <ListRow name="my-organization" className="flex-wrap gap-3">
      <div className="min-w-0 flex-1 basis-36 [overflow-wrap:anywhere]">
        <Text
          as="span"
          variant="bodySm"
          color="onCard"
          weight="medium"
          data-testid="my-organization-item-name"
        >
          {org.name}
        </Text>
        <MutedText className="block">{org.slug}</MutedText>
        {org.domain ? <MutedText className="block">{org.domain}</MutedText> : null}
      </div>
      {org.isOwner ? <Badge data-testid="my-organization-item-owner">Owner</Badge> : null}
      {org.isCurrent ? (
        <Badge data-testid="my-organization-current">Current</Badge>
      ) : (
        <QuietLink
          aria-label={`Switch to ${org.name} (${org.slug})`}
          data-testid="my-organization-switch"
          href={loginRedirect(SWITCH_RETURN_TO, { organization: org.organizationId }).href}
        >
          Switch
        </QuietLink>
      )}
      <LeaveOrganizationAlert
        pending={props.pending}
        org={org}
        onLeave={() => {
          onLeave(org.organizationId);
        }}
      />
    </ListRow>
  );
}

/** The no-memberships card. */
function MyOrganizationsEmptyState() {
  return (
    <EmptyState
      data-testid="my-organizations-empty"
      icon="🏢"
      message="You don't belong to any organizations yet."
    />
  );
}

function MembershipSearch(props: { value: string; onValueChange: (value: string) => void }) {
  const hydrated = useHydrated();
  return (
    <label className="mb-5 flex flex-col gap-2 text-sm font-medium">
      Find an organization
      <Input
        type="search"
        disabled={!hydrated}
        placeholder="Name, slug or domain"
        value={props.value}
        onChange={(event) => props.onValueChange(event.target.value)}
      />
    </label>
  );
}

export function MyOrganizations() {
  const [search, setSearch] = useState("");
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();
  const { data, isPending, isError, error, refetch } = useQuery(
    meGetOrganizationsOptions({ client: sdk.client }),
  );

  const leave = useMutation({
    ...organizationsLeaveMutation({ client: sdk.client }),
    meta: handledFailure(),
    onSuccess: () =>
      queryClient.invalidateQueries(queriesForOperation(meGetOrganizationsQueryKey())),
  });

  if (isPending) {
    return (
      <MutedText data-testid="my-organizations-loading" className="text-center py-12">
        Loading your organizations…
      </MutedText>
    );
  }

  // React Query retains the last resolved list across a failed background
  // refetch, so an error only takes over the screen when there is NO data to
  // fall back on — otherwise `data ?? []` would report a 500 as "none yet".
  if (isError && data === undefined) {
    return <FailureBanner data-testid="my-organizations-error" error={error} onRetry={refetch} />;
  }

  const orgs: readonly MyOrganizationDto[] = data ?? [];
  const term = search.trim().toLowerCase();
  const matches = orgs.filter((org) =>
    [org.name, org.slug, org.domain].some((value) => value?.toLowerCase().includes(term)),
  );

  return (
    <div>
      <FailureBanner
        data-testid="my-organizations-leave-error"
        className="mb-4"
        error={leave.error}
      />

      {orgs.length > 1 || search ? (
        <MembershipSearch value={search} onValueChange={setSearch} />
      ) : null}
      {orgs.length > 0 && matches.length === 0 ? (
        <MutedText role="status">
          No matching organizations. Try a different name or domain.
        </MutedText>
      ) : null}
      {orgs.length === 0 ? (
        <MyOrganizationsEmptyState />
      ) : (
        <ListCard name="my-organizations">
          {matches.map((org) => (
            <MyOrganizationRow
              key={org.organizationId}
              pending={leave.isPending}
              org={org}
              onLeave={(orgId) => {
                leave.mutate({ path: { id: orgId } });
              }}
            />
          ))}
        </ListCard>
      )}
      <CreateOrganizationForm />
    </div>
  );
}
