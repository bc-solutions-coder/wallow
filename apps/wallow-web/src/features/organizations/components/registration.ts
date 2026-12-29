import type { OrganizationClientRegistrationResponse } from "@bc-solutions-coder/sdk";
import { forkBranding } from "@bc-solutions-coder/styles";
import { z } from "zod";
import { telemetryEnvBlock } from "./telemetry-config";

export type ClientKind = "application" | "service-account";

export type Step = "basics" | "redirects" | "scopes" | "branding" | "review";
/** Newline-separated textarea input to the wire's `string[]`. */
export function toUriList(value: string): string[] {
  return value
    .split("\n")
    .map((uri) => uri.trim())
    .filter(Boolean);
}

/**
 * What the stepper collects. The URI lists are one newline-separated string
 * each; `scopes` is the granted codes. `.trim()` makes `"   "` fail the
 * `min(1)` without trimming the submitted value.
 */
export interface RegisterValues {
  name: string;
  refreshTokenLifetime: string;
  redirectUris: string;
  postLogoutRedirectUris: string;
  backchannelLogoutUri: string;
  backchannelLogoutSessionRequired: boolean;
  scopes: string[];
  brandingDisplayName: string;
  brandingTagline: string;
  enableObservability: boolean;
}

/**
 * The fork's own name is reserved for the platform itself — the same rule the
 * API enforces, checked here so the person hears it before submitting.
 */
export function isReservedDisplayName(value: string): boolean {
  return value.trim().toLowerCase() === forkBranding.appName.trim().toLowerCase();
}

/** The message both the stepper and the branding editor show for a reserved display name. */
export const RESERVED_DISPLAY_NAME_MESSAGE = `'${forkBranding.appName}' is reserved for the platform itself.`;

/** The API's bounds on a per-client refresh-token lifetime, in seconds. */
const REFRESH_LIFETIME_MIN_SECONDS = 60;
const REFRESH_LIFETIME_MAX_SECONDS = 31_536_000;

/** What the stepper and the settings editor say when the lifetime is out of bounds. */
export const REFRESH_LIFETIME_RANGE_MESSAGE = `Enter a whole number of seconds between ${REFRESH_LIFETIME_MIN_SECONDS} and ${REFRESH_LIFETIME_MAX_SECONDS}, or leave it blank.`;

const WHOLE_SECONDS = /^\d+$/u;

/**
 * Blank is always fine — the server's default applies; otherwise the value must
 * be a whole number of seconds within the API's bounds, the same rule the
 * server enforces, checked here so the person hears it before submitting.
 */
export function isValidRefreshLifetime(value: string): boolean {
  const trimmed = value.trim();
  if (trimmed === "") {
    return true;
  }
  if (!WHOLE_SECONDS.test(trimmed)) {
    return false;
  }
  const seconds = Number(trimmed);
  return seconds >= REFRESH_LIFETIME_MIN_SECONDS && seconds <= REFRESH_LIFETIME_MAX_SECONDS;
}

export function validWebUri(value: string, redirect: boolean): boolean {
  if (!/^https?:\/\//iu.test(value) || value.includes("#") || !URL.canParse(value)) {
    return false;
  }
  const url = new URL(value);
  return (
    !redirect ||
    url.protocol === "https:" ||
    url.hostname === "localhost" ||
    url.hostname === "[::1]" ||
    /^127\.\d+\.\d+\.\d+$/u.test(url.hostname)
  );
}

function redirects(message: string) {
  return z
    .string()
    .refine((value) => toUriList(value).length > 0, message)
    .refine(
      (value) => toUriList(value).every((uri) => validWebUri(uri, true)),
      "Use one HTTPS or local loopback URL per line, without a fragment.",
    );
}

export function registerSchemaFor(kind: ClientKind): z.ZodType<RegisterValues, RegisterValues> {
  return z.object({
    name: z.string().trim().min(1, "Name is required"),
    refreshTokenLifetime: z.string().refine(isValidRefreshLifetime, REFRESH_LIFETIME_RANGE_MESSAGE),
    redirectUris:
      kind === "application" ? redirects("Enter at least one redirect URI.") : z.string(),
    postLogoutRedirectUris:
      kind === "application"
        ? redirects("Enter a post-logout redirect URI for the SDK.")
        : z.string(),
    backchannelLogoutUri: z
      .string()
      .refine(
        (value) => !value.trim() || validWebUri(value.trim(), false),
        "Enter an absolute HTTP or HTTPS URL without a fragment.",
      ),
    backchannelLogoutSessionRequired: z.boolean(),
    scopes: z.array(z.string()).min(1, "Choose at least one scope"),
    brandingDisplayName: z
      .string()
      .refine((value) => !isReservedDisplayName(value), RESERVED_DISPLAY_NAME_MESSAGE),
    brandingTagline: z.string(),
    enableObservability: z.boolean(),
  });
}

/** Which step renders each field — where a server field error sends the user. */
export const STEP_OF_FIELD: Record<keyof RegisterValues, Step> = {
  name: "basics",
  refreshTokenLifetime: "basics",
  redirectUris: "redirects",
  postLogoutRedirectUris: "redirects",
  backchannelLogoutUri: "redirects",
  backchannelLogoutSessionRequired: "redirects",
  scopes: "scopes",
  brandingDisplayName: "branding",
  brandingTagline: "branding",
  enableObservability: "basics",
};

export function isFieldName(name: string): name is keyof RegisterValues {
  return Object.hasOwn(STEP_OF_FIELD, name);
}

/**
 * The wire body. A service account sends empty URI lists whatever the hidden
 * Redirects fields hold — the API ignores them, and the stepper never shows them.
 */
export function toRegisterBody(kind: ClientKind, values: RegisterValues) {
  const backchannel = values.backchannelLogoutUri.trim();
  const lifetime = values.refreshTokenLifetime.trim();
  const brandingDisplayName = values.brandingDisplayName.trim();
  const brandingTagline = values.brandingTagline.trim();
  return kind === "application"
    ? {
        kind,
        name: values.name.trim(),
        ...(values.enableObservability ? { enableObservability: true } : {}),
        // Left blank, the server applies its per-client default.
        refreshTokenLifetime: lifetime === "" ? undefined : Number(lifetime),
        redirectUris: toUriList(values.redirectUris),
        postLogoutRedirectUris: toUriList(values.postLogoutRedirectUris),
        backchannelLogoutUri: backchannel === "" ? undefined : backchannel,
        backchannelLogoutSessionRequired: values.backchannelLogoutSessionRequired,
        scopes: values.scopes,
        // Left blank, registration defaults the branding to the client name.
        branding:
          brandingDisplayName === "" && brandingTagline === ""
            ? undefined
            : {
                displayName: brandingDisplayName === "" ? undefined : brandingDisplayName,
                tagline: brandingTagline === "" ? undefined : brandingTagline,
              },
      }
    : {
        kind,
        name: values.name.trim(),
        ...(values.enableObservability ? { enableObservability: true } : {}),
        redirectUris: [],
        postLogoutRedirectUris: [],
        scopes: values.scopes,
      };
}

const COOKIE_PASSWORD_BYTES = 32;
const HEX_RADIX = 16;
const HEX_DIGITS_PER_BYTE = 2;

function randomHex(bytes: number): string {
  const buffer = new Uint8Array(bytes);
  crypto.getRandomValues(buffer);
  return Array.from(buffer, (byte) =>
    byte.toString(HEX_RADIX).padStart(HEX_DIGITS_PER_BYTE, "0"),
  ).join("");
}

/**
 * The env block the SDK reads, built once per reveal so a BFF's cookie password
 * is stable. An application feeds `createBffHandler`; a service account feeds
 * `createServiceClient`, so its block names the `OIDC_SERVICE_*` variables and
 * carries no redirect or cookie settings.
 */
export function buildEnvBlock(
  kind: ClientKind,
  result: OrganizationClientRegistrationResponse,
  rotated = false,
): string {
  if (rotated) {
    const variable = kind === "application" ? "OIDC_CLIENT_SECRET" : "OIDC_SERVICE_CLIENT_SECRET";
    return `${variable}=${result.clientSecret}`;
  }
  const { client } = result;
  const lines =
    kind === "application"
      ? [
          `OIDC_ISSUER=${result.issuer}`,
          `OIDC_CLIENT_ID=${client.clientId}`,
          `OIDC_CLIENT_SECRET=${result.clientSecret}`,
          `OIDC_REDIRECT_URI=${client.redirectUris[0] ?? ""}`,
          `OIDC_POST_LOGOUT_REDIRECT_URI=${client.postLogoutRedirectUris[0] ?? ""}`,
          `OIDC_SCOPES=${client.scopes.join(" ")}`,
          `BFF_API_BASE_URL=${result.apiBaseUrl}`,
          `COOKIE_PASSWORD=${randomHex(COOKIE_PASSWORD_BYTES)}`,
        ]
      : [
          `OIDC_ISSUER=${result.issuer}`,
          `OIDC_SERVICE_CLIENT_ID=${client.clientId}`,
          `OIDC_SERVICE_CLIENT_SECRET=${result.clientSecret}`,
          `OIDC_SERVICE_SCOPES=${client.scopes.join(" ")}`,
          `BFF_API_BASE_URL=${result.apiBaseUrl}`,
        ];
  if (result.telemetry) {
    lines.push(telemetryEnvBlock(result.telemetry));
  }
  return lines.join("\n");
}

export function validateStep(kind: ClientKind, step: Step, values: RegisterValues) {
  const fields: Partial<Record<keyof RegisterValues, string[]>> = {};
  const result = registerSchemaFor(kind).safeParse(values);
  if (!result.success) {
    for (const issue of result.error.issues) {
      const field = issue.path[0];
      if (typeof field === "string" && isFieldName(field) && STEP_OF_FIELD[field] === step) {
        fields[field] = [issue.message];
      }
    }
  }
  return fields;
}
