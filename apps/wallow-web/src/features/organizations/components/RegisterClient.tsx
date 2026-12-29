import { telemetryStatusLabel } from "./telemetry-config";
import {
  buildEnvBlock,
  isFieldName,
  toUriList,
  registerSchemaFor,
  STEP_OF_FIELD,
  toRegisterBody,
  validateStep,
  type ClientKind,
  type RegisterValues,
  type Step,
} from "./registration";
import { AppForm, FormError, SubmitButton, useAppForm } from "@bc-solutions-coder/forms";
import { useQuery, useQueryClient } from "@bc-solutions-coder/query";
import type { ApiScopeDto, OrganizationClientRegistrationResponse } from "@bc-solutions-coder/sdk";

import {
  Badge,
  Button,
  Card,
  CardHeader,
  Checkbox,
  CheckboxGroup,
  MutedText,
  Text,
} from "@bc-solutions-coder/ui";
import { useEffect, useMemo, useRef, useState } from "react";
import { useStore } from "@tanstack/react-form";
import { useRouteContext } from "@tanstack/react-router";

import { forkLinks } from "@shared/lib/fork-links";
import {
  organizationClientsListQueryKey,
  organizationClientsRegisterMutation,
  queriesForOperation,
  scopesListOptions,
  organizationsGetByIdOptions,
} from "../api";

export {
  isReservedDisplayName,
  RESERVED_DISPLAY_NAME_MESSAGE,
  type ClientKind,
} from "./registration";

const STEP_LABELS: Record<Step, string> = {
  basics: "Basics",
  redirects: "Redirects",
  scopes: "Scopes",
  branding: "Branding",
  review: "Review",
};

/** How each kind presents: its steps, copy, test-id prefix and quickstart. */
interface KindPresentation {
  readonly testIdPrefix: string;
  readonly steps: readonly Step[];
  readonly registerTitle: string;
  readonly revealTitle: string;
  readonly namePlaceholder: string;
  readonly fallbackError: string;
  /** Where the reveal's quickstart link lands, relative to the docs site. */
  readonly quickstartPage: string;
  readonly defaultScopes: readonly string[];
  /** Whether the picker offers OIDC's login scopes (meaningless to a service account). */
  readonly offersLoginScopes: boolean;
}

const KINDS: Record<ClientKind, KindPresentation> = {
  application: {
    testIdPrefix: "organization-detail-register",
    steps: ["basics", "redirects", "scopes", "branding", "review"],
    registerTitle: "Register application",
    revealTitle: "Application registered",
    namePlaceholder: "Dashboard",
    fallbackError: "Failed to register the application.",
    quickstartPage: "integrations/bff-pattern.html",
    defaultScopes: ["openid"],
    offersLoginScopes: true,
  },
  "service-account": {
    testIdPrefix: "organization-detail-register-service-account",
    steps: ["basics", "scopes", "review"],
    registerTitle: "Register service account",
    revealTitle: "Service account registered",
    namePlaceholder: "Nightly sync",
    fallbackError: "Failed to register the service account.",
    quickstartPage: "api/service-accounts.html",
    defaultScopes: [],
    offersLoginScopes: false,
  },
};

/** The test-id prefix a kind's stepper, reveal and ledger button hang off. */
export function registerTestIdPrefix(kind: ClientKind): string {
  return KINDS[kind].testIdPrefix;
}

/**
 * The first field carrying a server (`onServer`) error, if any. Read off
 * `fieldMeta` rather than the form-level map because `setErrorMap` fans the
 * per-field messages out to the fields themselves.
 */
function firstServerErrorField(
  fieldMeta: Partial<Record<string, { readonly errorMap: { readonly onServer?: unknown } }>>,
): keyof RegisterValues | undefined {
  const entry = Object.entries(fieldMeta).find(([, meta]) => meta?.errorMap.onServer !== undefined);
  const name: string | undefined = entry?.[0];
  return name !== undefined && isFieldName(name) ? name : undefined;
}

/**
 * The login scopes every application may request. They are OIDC's own, not
 * rows in the scope catalog, so the picker lists them ahead of it.
 */
const LOGIN_SCOPES: readonly { code: string; displayName: string }[] = [
  { code: "openid", displayName: "Sign-in identity (openid)" },
  { code: "profile", displayName: "Profile" },
  { code: "email", displayName: "Email" },
  { code: "offline_access", displayName: "Refresh tokens (offline_access)" },
];

function useRegisterClientForm(
  kind: ClientKind,
  orgId: string,
  onRegistered: (result: OrganizationClientRegistrationResponse) => void,
) {
  const { sdk } = useRouteContext({ from: "__root__" });
  const queryClient = useQueryClient();

  return useAppForm({
    schema: registerSchemaFor(kind),
    defaultValues: {
      name: "",
      refreshTokenLifetime: "",
      redirectUris: "",
      postLogoutRedirectUris: "",
      backchannelLogoutUri: "",
      backchannelLogoutSessionRequired: false,
      scopes: [...KINDS[kind].defaultScopes],
      brandingDisplayName: "",
      brandingTagline: "",
      enableObservability: false,
    },
    mutation: organizationClientsRegisterMutation({ client: sdk.client }),
    // Field by field, never a spread: the URI lists arrive as strings and an
    // empty back-channel URI is omitted.
    toVariables: (values) => ({
      path: { orgId },
      body: toRegisterBody(kind, values),
    }),
    onSuccess: (result) => {
      // Registering adds a row to the ledger the section renders above.
      void queryClient.invalidateQueries(
        queriesForOperation(
          organizationClientsListQueryKey({ client: sdk.client, path: { orgId } }),
        ),
      );
      // The secret is shown ONCE and never refetched, so the reveal cannot
      // read it back off the cache — the result is handed up.
      onRegistered(result);
    },
    fallbackError: KINDS[kind].fallbackError,
  });
}

type RegisterForm = ReturnType<typeof useRegisterClientForm>;

/** The stepper's fixed inputs, threaded to every part that renders a test id. */
interface Stepper {
  readonly kind: ClientKind;
  readonly form: RegisterForm;
}

/** The step rail: every step named, the current one marked. */
function StepRail(props: { kind: ClientKind; current: Step }) {
  const { steps, testIdPrefix } = KINDS[props.kind];
  return (
    <ol className="mb-6 flex flex-wrap gap-2" aria-label="Registration steps">
      {steps.map((step, index) => (
        <li
          key={step}
          aria-current={step === props.current ? "step" : undefined}
          className={`min-w-0 flex-1 border-t-4 pt-2 aria-[current=step]:min-w-fit ${index <= steps.indexOf(props.current) ? "border-primary" : "border-border"}`}
        >
          <Text
            as="span"
            variant="bodySm"
            className={step === props.current ? "whitespace-nowrap" : "sr-only md:not-sr-only"}
            weight={step === props.current ? "medium" : undefined}
            color={step === props.current ? "onCard" : "muted"}
            data-testid={step === props.current ? `${testIdPrefix}-step` : undefined}
          >
            {index + 1}. {STEP_LABELS[step]}
          </Text>
        </li>
      ))}
    </ol>
  );
}

function BasicsStep(props: Stepper) {
  const { kind, form } = props;
  return (
    <div className="space-y-4">
      <form.AppField name="name">
        {(field) => <field.TextField label="Name" placeholder={KINDS[kind].namePlaceholder} />}
      </form.AppField>
      <MutedText>
        The client id is derived from the organization and this name. Neither can be changed after
        registration.
      </MutedText>
      <form.AppField name="enableObservability">
        {(field) => <field.CheckboxField label="Enable observability" />}
      </form.AppField>
      <MutedText>
        Collect application logs, errors and request traces. Setup continues automatically if
        collection is temporarily unavailable.
      </MutedText>
      {kind === "application" ? <LifetimeBasics form={form} /> : null}
    </div>
  );
}

/** The application-only lifetime field on Basics; a service account has no refresh tokens. */
function LifetimeBasics(props: { form: RegisterForm }) {
  const { form } = props;
  return (
    <>
      <form.AppField name="refreshTokenLifetime">
        {(field) => (
          <field.TextField
            label="Refresh token lifetime (seconds)"
            optional
            inputMode="numeric"
            placeholder="86400"
          />
        )}
      </form.AppField>
      <MutedText>
        How long after sign-in a session lasts before the user must sign in again. Leave blank for
        the platform default; changeable later from the ledger, for new logins only.
      </MutedText>
    </>
  );
}

function RedirectsStep(props: { form: RegisterForm }) {
  const { form } = props;
  return (
    <div className="space-y-4">
      <form.AppField name="redirectUris">
        {(field) => (
          <field.TextareaField
            label="Redirect URIs"
            placeholder="https://app.example.com/bff/callback"
            rows={3}
          />
        )}
      </form.AppField>
      <MutedText>
        One per line. Each must be absolute and fragment-free, and use HTTPS or http://localhost.
      </MutedText>
      <form.AppField name="postLogoutRedirectUris">
        {(field) => (
          <field.TextareaField
            label="Post-logout redirect URIs"
            placeholder="https://app.example.com/"
            rows={2}
          />
        )}
      </form.AppField>
      <MutedText>
        The SDK uses the first URL in each list. Choose where users return after signing out.
      </MutedText>
      <form.AppField name="backchannelLogoutUri">
        {(field) => <field.TextField label="Back-channel logout URI" optional />}
      </form.AppField>
      <form.AppField name="backchannelLogoutSessionRequired">
        {(field) => (
          <field.CheckboxField
            label="Require a session id in logout tokens"
            description="Guarantees the sid claim in back-channel logout tokens, for relying parties that end one session at a time."
          />
        )}
      </form.AppField>
    </div>
  );
}

/**
 * The optional branding step: what END USERS see on the sign-in screen, as
 * opposed to Basics' internal ledger name. Both fields may stay blank —
 * registration then defaults the display name to the client name — and the
 * full editor (logo, theme) lives on the ledger row after registration.
 */
function BrandingStep(props: Stepper) {
  const { form } = props;
  return (
    <div className="space-y-4">
      <form.AppField name="brandingDisplayName">
        {(field) => <field.TextField label="Display name" optional />}
      </form.AppField>
      <form.AppField name="brandingTagline">
        {(field) => <field.TextField label="Tagline" optional />}
      </form.AppField>
      <MutedText>
        Shown to end users on the sign-in screen. Leave blank to use the application name; logo and
        theme colours can be added from the ledger after registration.
      </MutedText>
    </div>
  );
}

/** One scope checkbox; platform-only scopes render disabled with a badge. */
function ScopeOption(props: {
  prefix: string;
  code: string;
  displayName: string;
  platformOnly: boolean;
}) {
  const { prefix, code, displayName, platformOnly } = props;
  const testId = `${prefix}-scope-${code.replaceAll(".", "-")}`;
  return (
    <label className="flex flex-wrap items-center gap-3 [overflow-wrap:anywhere]">
      <Checkbox.Root name={code} disabled={platformOnly} data-testid={testId}>
        <Checkbox.Indicator>✓</Checkbox.Indicator>
      </Checkbox.Root>
      <Text as="span" variant="bodySm" color="onCard">
        {displayName}
      </Text>
      <Text as="span" variant="bodySm" color="muted" className="font-mono">
        {code}
      </Text>
      {platformOnly ? <Badge data-testid={`${testId}-platform-only`}>Platform only</Badge> : null}
    </label>
  );
}

function ScopePicker(props: {
  kind: ClientKind;
  value: readonly string[];
  onChange: (next: string[]) => void;
  disabled: boolean;
  catalog: readonly ApiScopeDto[];
  catalogFailed: boolean;
  loading: boolean;
  retry: () => void;
  error: string | undefined;
}) {
  const { kind, value, onChange, disabled, catalog, catalogFailed, error } = props;
  const { testIdPrefix, offersLoginScopes } = KINDS[kind];
  const loginScopes = offersLoginScopes ? LOGIN_SCOPES : [];
  return (
    <fieldset className="space-y-3" tabIndex={-1} aria-invalid={error !== undefined}>
      <Text as="legend" variant="body" weight="medium" color="onCard">
        Scopes
      </Text>
      <CheckboxGroup
        value={[...value]}
        onValueChange={(next: string[]) => {
          onChange(next);
        }}
        disabled={disabled}
      >
        {offersLoginScopes ? <MutedText>Sign-in permissions</MutedText> : null}
        {loginScopes.map((scope) => (
          <ScopeOption
            key={scope.code}
            prefix={testIdPrefix}
            code={scope.code}
            displayName={scope.displayName}
            platformOnly={false}
          />
        ))}
        <MutedText>API permissions</MutedText>
        {catalog.map((scope) => (
          <ScopeOption
            key={scope.code}
            prefix={testIdPrefix}
            code={scope.code}
            displayName={scope.displayName}
            platformOnly={scope.platformOnly}
          />
        ))}
      </CheckboxGroup>
      {props.loading ? <MutedText role="status">Loading API permissions…</MutedText> : null}
      {catalogFailed ? (
        <div role="alert" data-testid={`${testIdPrefix}-scopes-catalog-error`}>
          <MutedText>Could not load API permissions.</MutedText>
          <Button
            type="button"
            variant="secondary"
            className="w-auto"
            disabled={props.loading || disabled}
            onClick={() => {
              props.retry();
            }}
          >
            Retry
          </Button>
        </div>
      ) : null}
      {!props.loading && !catalogFailed && !catalog.some((scope) => !scope.platformOnly) ? (
        <MutedText>No API permissions available for this organization.</MutedText>
      ) : null}
      {error === undefined ? null : (
        <Text
          as="span"
          variant="bodySm"
          color="destructive"
          role="alert"
          data-testid={`${testIdPrefix}-scopes-error`}
        >
          {error}
        </Text>
      )}
    </fieldset>
  );
}

function ScopesStep(props: Stepper) {
  const { kind, form } = props;
  const { sdk } = useRouteContext({ from: "__root__" });
  const { data, isError, isFetching, refetch } = useQuery(
    scopesListOptions({ client: sdk.client }),
  );
  return (
    <form.AppField name="scopes">
      {(field) => (
        <ScopePicker
          kind={kind}
          value={field.state.value}
          onChange={field.handleChange}
          disabled={form.wallow.pending}
          catalog={data ?? []}
          catalogFailed={isError}
          loading={isFetching}
          retry={() => {
            void refetch();
          }}
          error={firstMessage(field.state.meta.errors)}
        />
      )}
    </form.AppField>
  );
}

function firstMessage(errors: readonly unknown[]): string | undefined {
  const first: unknown = errors[0];
  if (typeof first === "string") {
    return first;
  }
  if (typeof first === "object" && first !== null && "message" in first) {
    const { message } = first as { message: unknown };
    return typeof message === "string" ? message : undefined;
  }
  return undefined;
}

function StepFooter(props: {
  kind: ClientKind;
  form: RegisterForm;
  step: Step;
  onBack: () => void;
  onNext: () => void;
  onCancel: () => void;
}) {
  const { kind, form, step, onBack, onNext, onCancel } = props;
  const { steps, testIdPrefix } = KINDS[kind];
  const pending = form.wallow.pending;
  const index = steps.indexOf(step);
  const isFirst = index === 0;
  const isLast = index === steps.length - 1;
  return (
    <div
      className="flex flex-wrap items-center gap-2 border-t border-border pt-4"
      // Blurring a field clears its error and can move the footer out from under
      // the pointer between press and release. The new step takes focus on click.
      onMouseDown={(event) => {
        if (
          event.target instanceof Element &&
          event.target.closest("button") &&
          document.activeElement?.getAttribute("aria-invalid") === "true"
        ) {
          event.preventDefault();
        }
      }}
    >
      <Button
        type="button"
        variant="secondary"
        className="w-auto"
        disabled={isFirst || pending}
        onClick={onBack}
        data-testid={`${testIdPrefix}-back`}
      >
        Back
      </Button>
      {isLast ? null : (
        <Button
          type="button"
          className="w-auto"
          disabled={pending}
          onClick={onNext}
          data-testid={`${testIdPrefix}-next`}
        >
          Next
        </Button>
      )}
      {isLast ? (
        <SubmitButton className="w-auto rounded-full" pendingLabel="Registering…">
          Register
        </SubmitButton>
      ) : null}
      <Button
        type="button"
        variant="secondary"
        className="ml-auto w-auto"
        disabled={pending}
        onClick={onCancel}
        data-testid={`${testIdPrefix}-cancel`}
      >
        Cancel
      </Button>
    </div>
  );
}

function ReviewStep({ kind, form, orgId }: Stepper & { orgId: string }) {
  const { sdk } = useRouteContext({ from: "__root__" });
  const { data } = useQuery(
    organizationsGetByIdOptions({ client: sdk.client, path: { id: orgId } }),
  );
  const values = useStore(form.store, (state) => state.values);
  const rows = [
    ["Organization", data?.name ?? orgId],
    ["Name", values.name.trim()],
    ["Permissions", values.scopes.join(", ")],
    ["Observability", values.enableObservability ? "Enabled" : "Disabled"],
  ];
  if (kind === "application") {
    rows.push(
      ["Redirect URIs", toUriList(values.redirectUris).join("\n")],
      ["Post-logout redirect URIs", toUriList(values.postLogoutRedirectUris).join("\n")],
      ["Back-channel logout", values.backchannelLogoutUri.trim() || "None"],
      ["Require session ID", values.backchannelLogoutSessionRequired ? "Yes" : "No"],
      [
        "Refresh lifetime",
        values.refreshTokenLifetime.trim()
          ? `${values.refreshTokenLifetime.trim()} seconds`
          : "Platform default",
      ],
      ["Display name", values.brandingDisplayName.trim() || values.name.trim()],
      ["Tagline", values.brandingTagline.trim() || "None"],
    );
  }
  return (
    <dl
      className="grid gap-3 rounded-md border border-border p-4"
      data-testid={`${KINDS[kind].testIdPrefix}-review`}
    >
      {rows.map(([label, value]) => (
        <div key={label} className="grid gap-1 sm:grid-cols-2">
          <dt className="text-sm text-muted-foreground">{label}</dt>
          <dd className="whitespace-pre-line text-sm [overflow-wrap:anywhere]">{value}</dd>
        </div>
      ))}
    </dl>
  );
}

const STEP_BACK = -1;
const STEP_FORWARD = 1;

/**
 * Every step stays mounted so its values survive navigation; only the current
 * one is shown.
 */
function StepPanels(props: Stepper & { step: Step }) {
  const { kind, form, step } = props;
  return (
    <>
      <div hidden={step !== "basics"}>
        <BasicsStep kind={kind} form={form} />
      </div>
      {KINDS[kind].steps.includes("redirects") ? (
        <div hidden={step !== "redirects"}>
          <RedirectsStep form={form} />
        </div>
      ) : null}
      <div hidden={step !== "scopes"}>
        <ScopesStep kind={kind} form={form} />
      </div>
      {KINDS[kind].steps.includes("branding") ? (
        <div hidden={step !== "branding"}>
          <BrandingStep kind={kind} form={form} />
        </div>
      ) : null}
    </>
  );
}

/**
 * The stepper card. Every step stays mounted; the inactive ones are hidden so
 * a value typed on Basics survives a trip to Scopes and back.
 */
export function RegisterClient(props: {
  kind: ClientKind;
  orgId: string;
  onRegistered: (result: OrganizationClientRegistrationResponse) => void;
  onCancel: () => void;
}) {
  const { kind, orgId, onRegistered, onCancel } = props;
  const { steps, testIdPrefix, registerTitle } = KINDS[kind];
  const form = useRegisterClientForm(kind, orgId, onRegistered);
  const [step, setStep] = useState<Step>("basics");
  const serverErrorField: keyof RegisterValues | undefined = useStore(form.store, (state) =>
    firstServerErrorField(state.fieldMeta),
  );

  // Only a new error should navigate. The store may still hold the previous
  // field while clearServerErrors propagates on a step change.
  const [previousErrorField, setPreviousErrorField] = useState<keyof RegisterValues | undefined>();
  if (previousErrorField !== serverErrorField) {
    setPreviousErrorField(serverErrorField);
    if (serverErrorField !== undefined) {
      setStep(STEP_OF_FIELD[serverErrorField]);
    }
  }

  const panel = useRef<HTMLDivElement>(null);
  const focusedStep = useRef<Step | undefined>(undefined);
  useEffect(() => {
    // Focus a new panel or its first invalid control. Clearing an error while
    // editing the current step must leave focus in the input.
    if (focusedStep.current === step && serverErrorField === undefined) {
      return;
    }
    focusedStep.current = step;
    const root = panel.current;
    const invalid = root?.querySelector<HTMLElement>('[aria-invalid="true"]:not([hidden] *)');
    (invalid ?? root)?.focus();
  }, [step, serverErrorField]);

  const move = (delta: number): void => {
    if (form.wallow.pending) {
      return;
    }
    form.wallow.clearServerErrors();
    if (delta === STEP_FORWARD) {
      const fields = validateStep(kind, step, form.state.values);
      if (Object.keys(fields).length > 0) {
        form.setErrorMap({ onServer: { fields } });
        return;
      }
    }
    const index = steps.indexOf(step) + delta;
    const next: Step | undefined = steps[index];
    if (next !== undefined) {
      setStep(next);
    }
  };

  const registrationForm = (
    <AppForm form={form} testIdPrefix={testIdPrefix} className="space-y-6">
      <StepPanels kind={kind} form={form} step={step} />
      {step === "review" ? <ReviewStep kind={kind} form={form} orgId={orgId} /> : null}
      <FormError />
      <StepFooter
        kind={kind}
        form={form}
        step={step}
        onBack={() => {
          move(STEP_BACK);
        }}
        onNext={() => {
          move(STEP_FORWARD);
        }}
        onCancel={onCancel}
      />
    </AppForm>
  );
  return (
    <Card data-testid={`${testIdPrefix}-card`}>
      <CardHeader title={registerTitle} />
      <div
        ref={panel}
        tabIndex={-1}
        role="group"
        aria-label={STEP_LABELS[step]}
        onSubmitCapture={(event) => {
          if (step !== "review" || form.wallow.pending) {
            event.preventDefault();
            event.stopPropagation();
            move(STEP_FORWARD);
          }
        }}
      >
        <StepRail kind={kind} current={step} />
        {registrationForm}
      </div>
    </Card>
  );
}

function quickstartHref(kind: ClientKind): string {
  const { docsUrl } = forkLinks();
  const base = docsUrl.endsWith("/") ? docsUrl : `${docsUrl}/`;
  return new URL(KINDS[kind].quickstartPage, base).href;
}

function RevealRow(props: { label: string; value: string; testId: string }) {
  return (
    <div className="space-y-1">
      <Text as="span" variant="bodySm" color="muted">
        {props.label}
      </Text>
      <Text
        as="code"
        variant="bodySm"
        color="onCard"
        className="block font-mono [overflow-wrap:anywhere]"
        data-testid={props.testId}
      >
        {props.value}
      </Text>
    </div>
  );
}

function RevealActions(props: {
  kind: ClientKind;
  rotated: boolean;
  env: string;
  onDone: () => void;
}) {
  const { kind, env, onDone } = props;
  const { testIdPrefix } = KINDS[kind];
  const [status, setStatus] = useState<"idle" | "copied" | "manual">("idle");
  const label = props.rotated ? "Copy secret variable" : "Copy env block";
  async function copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(env);
      setStatus("copied");
    } catch {
      setStatus("manual");
    }
  }
  return (
    <div className="flex flex-wrap items-center gap-3">
      <Button
        type="button"
        className="w-auto"
        onClick={() => {
          void copy();
        }}
        data-testid={`${testIdPrefix}-copy-env`}
      >
        {status === "copied" ? "Copied" : label}
      </Button>
      {status === "manual" ? (
        <MutedText role="alert">
          Clipboard unavailable. Select the configuration above and copy it manually before choosing
          Done.
        </MutedText>
      ) : null}
      <Button
        render={<a href={quickstartHref(kind)} target="_blank" rel="noreferrer" />}
        nativeButton={false}
        variant="secondary"
        className="w-auto no-underline"
        data-testid={`${testIdPrefix}-quickstart`}
      >
        Open quickstart
      </Button>
      <Button
        type="button"
        variant="secondary"
        className="w-auto"
        onClick={onDone}
        data-testid={`${testIdPrefix}-done`}
      >
        Done
      </Button>
    </div>
  );
}

/**
 * The one-time reveal: client id, secret, and the env block, shown once. A
 * rotation reuses it under its own `title`; the reveal is otherwise the same.
 */
export function RegistrationReveal(props: {
  kind: ClientKind;
  result: OrganizationClientRegistrationResponse;
  onDone: () => void;
  title?: string;
  rotated?: boolean;
}) {
  const { kind, result, onDone, title } = props;
  const { testIdPrefix, revealTitle } = KINDS[kind];
  const rotated = props.rotated ?? false;
  const env: string = useMemo(() => buildEnvBlock(kind, result, rotated), [kind, result, rotated]);
  return (
    <Card data-testid={`${testIdPrefix}-success`}>
      <CardHeader
        title={title ?? revealTitle}
        description="Copy the client secret now — it is shown once and cannot be retrieved later."
      />
      <RevealRow
        label="Client id"
        value={result.client.clientId}
        testId={`${testIdPrefix}-client-id`}
      />
      <RevealRow
        label="Client secret"
        value={result.clientSecret}
        testId={`${testIdPrefix}-client-secret`}
      />
      <pre
        data-testid={`${testIdPrefix}-env`}
        className="overflow-x-auto rounded-md border border-border bg-background p-4 font-mono text-sm text-foreground"
      >
        {env}
      </pre>
      {result.telemetry ? (
        <MutedText>
          Observability: {telemetryStatusLabel(result.client.telemetry?.status ?? "pending")}
        </MutedText>
      ) : null}
      {result.client.telemetry?.failure ? (
        <MutedText>{result.client.telemetry.failure}</MutedText>
      ) : null}
      <RevealActions rotated={rotated} kind={kind} env={env} onDone={onDone} />
    </Card>
  );
}
