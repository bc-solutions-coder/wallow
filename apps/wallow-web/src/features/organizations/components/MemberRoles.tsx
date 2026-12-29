/**
 * Role writes target the active organization. Only enable them for its roster
 * and send the expected organization with each write to catch session changes.
 */
import {
  AppForm,
  FormError,
  type SelectFieldOption,
  SubmitButton,
  useAppForm,
} from "@bc-solutions-coder/forms";
import { useMutation, useQuery, useQueryClient } from "@bc-solutions-coder/query";
import type { OrganizationDto, RoleResponse, UserDto, WallowSdk } from "@bc-solutions-coder/sdk";
import {
  Badge,
  Button,
  EmptyState,
  FailureBanner,
  ListCard,
  ListRow,
  MutedText,
  Text,
} from "@bc-solutions-coder/ui";
import { useRouteContext } from "@tanstack/react-router";
import type { ReactNode } from "react";
import { z } from "zod";

import {
  organizationsGetAllOptions,
  organizationsGetMembersOptions,
  organizationsGetMembersQueryKey,
  queriesForOperation,
  rolesGetRolesOptions,
  usersAssignRoleMutation,
  usersRemoveRoleMutation,
} from "../api";

function isCallersOwnOrg(orgs: readonly OrganizationDto[] | undefined, orgId: string): boolean {
  return (orgs ?? []).some((org) => org.id === orgId);
}

/** The roles catalog as `SelectField` options, dropping any nameless entry. */
function toRoleOptions(roles: readonly RoleResponse[] | undefined): readonly SelectFieldOption[] {
  return (roles ?? [])
    .map((role) => role.name)
    .filter((name): name is string => name !== null && name !== "")
    .map((name) => ({ value: name, label: name }));
}

/** The filter both mutations invalidate through: every cached read of the members operation. */
function membersOfOperation(client: WallowSdk["client"], orgId: string) {
  return queriesForOperation(organizationsGetMembersQueryKey({ client, path: { id: orgId } }));
}

const assignRoleSchema = z.object({
  roleName: z.string().trim().min(1, "Role is required"),
});

/**
 * One member row's assign-role form. Its own top-level component so its
 * `AppForm` tree starts at JSX depth 0, same trick `OrganizationDetail`'s
 * `RegisterClientForm` split uses to stay within `react/jsx-max-depth: 2`.
 */
function AssignRoleForm(props: {
  assign: ReturnType<typeof usersAssignRoleMutation>;
  roleOptions: readonly SelectFieldOption[];
  userId: string;
  onAssigned: () => void;
}): ReactNode {
  const { assign, roleOptions, userId, onAssigned } = props;

  const form = useAppForm({
    schema: assignRoleSchema,
    defaultValues: { roleName: "" },
    mutation: assign,
    toVariables: (values) => ({
      path: { userId },
      body: { roleName: values.roleName },
    }),
    onSuccess: () => {
      onAssigned();
      form.reset();
    },
    fallbackError: "Could not assign the role.",
  });

  return (
    <AppForm
      form={form}
      testIdPrefix="organization-member-role"
      className="flex flex-wrap items-end gap-3"
    >
      <form.AppField name="roleName">
        {(field) => (
          <field.SelectField label="Role" options={roleOptions} placeholder="Choose a role" />
        )}
      </form.AppField>

      <SubmitButton className="w-auto">Assign</SubmitButton>

      <FormError />
    </AppForm>
  );
}

/** One role badge, with an optional remove action (absent for a foreign org). */
function RoleChip(props: {
  roleName: string;
  onRemove: ((roleName: string) => void) | undefined;
}): ReactNode {
  const { roleName, onRemove } = props;
  return (
    <div className="inline-flex items-center gap-1">
      <Badge>{roleName}</Badge>
      {onRemove === undefined ? null : (
        <Button
          type="button"
          variant="destructive"
          className="w-auto"
          data-testid="member-role-remove"
          onClick={() => {
            onRemove(roleName);
          }}
        >
          Remove
        </Button>
      )}
    </div>
  );
}

/** A member's roles, or a note that they have none. */
function MemberRoleChips(props: {
  roles: readonly string[];
  onRemove: ((roleName: string) => void) | undefined;
}): ReactNode {
  const { roles, onRemove } = props;

  if (roles.length === 0) {
    return <MutedText className="block mt-1">No roles</MutedText>;
  }

  return (
    <div className="flex flex-wrap gap-2 mt-1">
      {roles.map((roleName) => (
        <RoleChip key={roleName} roleName={roleName} onRemove={onRemove} />
      ))}
    </div>
  );
}

/**
 * A single member row. `ListRow` derives the row's test id from `name` as
 * `member-role-item`. The assign form and the per-role remove action render
 * only when `isOwnOrg` — the own-org gate.
 */
function MemberRolesRow(props: {
  member: UserDto;
  isOwnOrg: boolean;
  roleOptions: readonly SelectFieldOption[];
  assign: ReturnType<typeof usersAssignRoleMutation>;
  onAssigned: () => void;
  onRemove: (userId: string, roleName: string) => void;
}): ReactNode {
  const { member, isOwnOrg, roleOptions, assign, onAssigned, onRemove } = props;

  return (
    <ListRow name="member-role" className="flex-wrap gap-3 [overflow-wrap:anywhere]">
      <div>
        <Text as="span" variant="bodySm" color="onCard" weight="medium">
          {member.firstName} {member.lastName}
        </Text>
        <MutedText className="block">{member.email}</MutedText>
        <MemberRoleChips
          roles={member.roles}
          onRemove={
            isOwnOrg
              ? (roleName) => {
                  onRemove(member.id, roleName);
                }
              : undefined
          }
        />
      </div>
      {isOwnOrg ? (
        <AssignRoleForm
          assign={assign}
          roleOptions={roleOptions}
          userId={member.id}
          onAssigned={onAssigned}
        />
      ) : null}
    </ListRow>
  );
}

/** The loaded roster: empty state or the row list. */
function MemberRolesTable(props: {
  members: readonly UserDto[];
  isOwnOrg: boolean;
  roleOptions: readonly SelectFieldOption[];
  assign: ReturnType<typeof usersAssignRoleMutation>;
  onAssigned: () => void;
  onRemove: (userId: string, roleName: string) => void;
}): ReactNode {
  const { members, isOwnOrg, roleOptions, assign, onAssigned, onRemove } = props;

  if (members.length === 0) {
    return <EmptyState data-testid="member-roles-empty" message="No members yet." />;
  }

  return (
    <ListCard name="member-roles">
      {members.map((member) => (
        <MemberRolesRow
          key={member.id}
          member={member}
          isOwnOrg={isOwnOrg}
          roleOptions={roleOptions}
          assign={assign}
          onAssigned={onAssigned}
          onRemove={onRemove}
        />
      ))}
    </ListCard>
  );
}

/**
 * The query-backed half of the section — loading, errored, or the loaded
 * table. Its own component so the three states read as statements rather
 * than as a ternary chain wedged into the section's JSX.
 */
function RosterRegion(props: {
  members: readonly UserDto[] | undefined;
  isPending: boolean;
  isError: boolean;
  error: unknown;
  onRetry: () => void;
  isOwnOrg: boolean;
  roleOptions: readonly SelectFieldOption[];
  assign: ReturnType<typeof usersAssignRoleMutation>;
  onAssigned: () => void;
  onRemove: (userId: string, roleName: string) => void;
}): ReactNode {
  const {
    members,
    isPending,
    isError,
    error,
    onRetry,
    isOwnOrg,
    roleOptions,
    assign,
    onAssigned,
    onRemove,
  } = props;

  if (isPending) {
    return (
      <MutedText data-testid="member-roles-loading" className="text-center py-8">
        Loading members…
      </MutedText>
    );
  }

  // Only when there is no cached roster to fall back on: otherwise a failed
  // background refetch would replace a real roster with a banner.
  if (isError && members === undefined) {
    return <FailureBanner data-testid="member-roles-error" error={error} onRetry={onRetry} />;
  }

  return (
    <MemberRolesTable
      members={members ?? []}
      isOwnOrg={isOwnOrg}
      roleOptions={roleOptions}
      assign={assign}
      onAssigned={onAssigned}
      onRemove={onRemove}
    />
  );
}

export function MemberRoles(props: { orgId: string }): ReactNode {
  const { orgId } = props;
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();

  const orgsQuery = useQuery(organizationsGetAllOptions({ client: sdk.client }));
  const membersQuery = useQuery(
    organizationsGetMembersOptions({ client: sdk.client, path: { id: orgId } }),
  );
  const rolesQuery = useQuery(rolesGetRolesOptions({ client: sdk.client }));

  const isOwnOrg = orgsQuery.isSuccess && isCallersOwnOrg(orgsQuery.data, orgId);
  const target = { client: sdk.client, query: { expectedOrganizationId: orgId } };
  const roleOptions: readonly SelectFieldOption[] = toRoleOptions(rolesQuery.data);

  // A refused role removal is the toast's to show; the roster carries no surface for it.
  const removeRole = useMutation({
    ...usersRemoveRoleMutation(target),
    onSuccess: () => queryClient.invalidateQueries(membersOfOperation(sdk.client, orgId)),
  });

  return (
    <div>
      <Text as="h2" variant="subheading" className="mb-4" data-testid="member-roles-heading">
        Member roles
      </Text>

      {orgsQuery.isError ? (
        <FailureBanner
          data-testid="member-roles-organization-error"
          error={orgsQuery.error}
          onRetry={() => orgsQuery.refetch()}
        />
      ) : null}
      {isOwnOrg && rolesQuery.isError ? (
        <FailureBanner
          data-testid="member-roles-catalog-error"
          error={rolesQuery.error}
          onRetry={() => rolesQuery.refetch()}
        />
      ) : null}
      {orgsQuery.isPending || (isOwnOrg && rolesQuery.isPending) ? (
        <MutedText>Checking available roles…</MutedText>
      ) : null}
      {isOwnOrg && rolesQuery.isSuccess && roleOptions.length === 0 ? (
        <MutedText>No roles available to assign.</MutedText>
      ) : null}
      {orgsQuery.isSuccess && !isOwnOrg ? (
        <MutedText data-testid="member-roles-foreign-org" className="block mb-4">
          You can only manage roles for your own organization.
        </MutedText>
      ) : null}

      <fieldset className="min-w-0" disabled={removeRole.isPending}>
        <RosterRegion
          key={orgId}
          members={membersQuery.data}
          isPending={membersQuery.isPending}
          isError={membersQuery.isError}
          error={membersQuery.error}
          onRetry={() => membersQuery.refetch()}
          isOwnOrg={isOwnOrg && rolesQuery.isSuccess && roleOptions.length > 0}
          roleOptions={roleOptions}
          assign={usersAssignRoleMutation(target)}
          onAssigned={() => {
            void queryClient.invalidateQueries(membersOfOperation(sdk.client, orgId));
          }}
          onRemove={(userId, roleName) => {
            removeRole.mutate({ path: { userId, roleName } });
          }}
        />
      </fieldset>
    </div>
  );
}
