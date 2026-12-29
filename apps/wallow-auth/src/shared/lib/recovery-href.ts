import { toAppHref } from "./base-path";
import { decideReturnUrl } from "./return-url";

/** Carry only a safe return URL between sign-in and password recovery in this browser. */
export function recoveryHref(path: "/login" | "/forgot-password", returnUrl?: string): string {
  const destination = decideReturnUrl(returnUrl, "empty-ok");
  return destination.verdict === "accept"
    ? toAppHref(`${path}?returnUrl=${encodeURIComponent(destination.returnUrl)}`)
    : toAppHref(path);
}
