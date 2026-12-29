# Dashboard implementation plan

Scope covers the authenticated Wallow dashboard, its shared controls and the API contracts needed by those controls. The later [Auth and homepage review](auth-home-review.md) covers those surfaces separately. Work from the browser regressions against 97f3359. The phases define release order. Work on independent components can proceed concurrently.

## 1. Protect edits, secrets and destructive actions

1. Reproduce the wrong-client PATCH with two applications. Bind editors to organization, operation and client. Keep other actions unavailable until the open task finishes. Move the task next to its heading and restore focus on close.
2. Treat pending requests, empty results and failures separately. Block branding writes after a failed read, offer retry and preserve existing server values. Disable cancellation while creating credentials.
3. Reserve the reveal until Done. Reset revoke consent on every rotation, show a clipboard fallback and keep the existing session cookie key on rotation.
4. Show organization administration below everyday work. Confirm archive by name with a credential warning. Return archive status from the API and present only the applicable action.
5. Verify two-client edits, repeated rotation, failure recovery, delayed responses, keyboard focus, archive cancel/confirm and one-time secret handling in Chromium.

## 2. Make the active organization explicit

1. Resolve the tenant by ID before search or pagination. Return active membership context. Include the organization expected by the UI in role writes and reject a stale context server-side.
2. Add first-organization creation to My Organizations. Show names, slugs, current membership and descriptive actions. Keep tenant and role lookup failures distinct and retryable.
3. Store an optional normalized DNS domain as display metadata. Reject malformed values, allow shared domains and keep existing rows nullable. A domain never grants membership, verifies ownership or authorizes a redirect.
4. Apply the additive Identity database migration before deploying the API. Refresh the OpenAPI snapshot and generated SDK, then deploy the UI. If rolling back, revert the UI and API first and retain the nullable column to avoid data loss.
5. Verify normalization, persistence, tenant paging, stale role requests, empty membership creation, switching, accessible names and failure recovery. Check a tenant beyond the first 20 and stale tabs against a seeded backend before release.

## 3. Rebuild application and service-account registration

1. Validate each step and focus the first error. Preserve values on Back. Skip callback and branding fields for service accounts.
2. Explain redirect requirements and support correcting callback configuration. Distinguish loading, empty, failed and ready permission catalogs with a retry action.
3. Review organization, name, requested permissions and applicable URLs before one final submission. Handle field errors on earlier steps. Protect the pending state.
4. Supply usable initial configuration and a rotation-specific copy flow. Verify blank and malformed inputs, lifetime bounds, copied variables, failed clipboard access, app registration and service-account registration. Update cross-app journeys for the new sequence.

## 4. Verify dashboard usability and integration

1. Contain keyboard focus in mobile navigation, restore it on close and keep short dialogs scrollable. Check long content and narrow screens.
2. Confirm connected-application withdrawal. Prevent duplicate submissions. Keep inquiry status drafts and list data consistent with server changes.
3. Run the web, navigation, UI and relevant SDK suites, Identity tests, type checks and changed-file lint. Inspect any skipped tests and generated changes.
4. Before deployment run cross-app journeys on a seeded stack, including organization creation, switching, registration and archive refusal. Check keyboard-only use, 200% zoom, 320/375/768/1440 widths and short landscape screens. Record any verification gaps separately from passing tests.

## Verification checklist

Use the project versions of Node and .NET, install the locked workspace dependencies and Playwright Chromium, and run these commands from the repository root.

```sh
pnpm --dir apps/wallow-web typecheck
pnpm --dir apps/wallow-web test --maxWorkers=3
pnpm --dir packages/navigation test
pnpm --dir packages/ui test dialog.test
pnpm --dir packages/sdk test src/server/config.test.ts
dotnet test api/tests/Modules/Identity/Wallow.Identity.Tests
pnpm --dir apps/wallow-web build
```

| Case | Regression coverage |
| --- | --- |
| Edit Alpha and then Beta, close a removed client, correct invalid callbacks, prevent abandoned registration and secret dismissal, retry a branding read, reset revocation | OrganizationDetail.safety.test.tsx |
| Cancel archive, confirm the named organization and reactivate an archived organization | OrganizationDetail.test.tsx |
| Select by domain or slug, distinguish names and active state, create the first organization | MyOrganizations.test.tsx, CreateOrganizationForm.test.tsx, organization-domain.test.ts |
| Keep stale role writes out of the new tenant, handle failed permission reads | MemberRoles.test.tsx, UsersControllerAdditionalTests.cs |
| Validate and reload a domain, filter within the active tenant, resolve active membership | OrganizationsControllerTests.cs, OrganizationServiceTests.cs, MeControllerTests.cs |
| Handle invalid fields, step changes, server corrections, denied clipboard access and failed scope requests | OrganizationDetail.forms.test.tsx, OrganizationDetail.clients.test.tsx, OrganizationDetail.service-accounts.test.tsx |
| Check the SDK accepts copied settings and rotation preserves unrelated credentials | registration.test.ts, config.test.ts |
| Preserve keyboard navigation, dialog reachability, draft state and list freshness | app-shell.mobile.test.tsx, DashboardLayout.test.tsx, ConnectedAppsSection.test.tsx, InquiryDetail.test.tsx |

Run the cross-app Playwright configuration against a disposable seeded stack using the repository's `scripts/e2e.sh` workflow. On that stack the registration journeys create disposable applications and service accounts, check their one-time reveal and reload the saved clients. When run by hand against an existing developer server they intercept the final POST to avoid creating credentials.
