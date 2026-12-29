/** Display metadata only. This does not verify control of a domain or authorize redirects. */
export function normalizeDomain(value: string): string {
  return value.trim().replace(/\.$/u, "").toLowerCase();
}

const MAX_DOMAIN_LENGTH = 253;
const dnsLabel = /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/u;

export function validOptionalDomain(value: string): boolean {
  if (value.trim() === "") {
    return true;
  }
  if (!/^[A-Za-z0-9.-]+$/u.test(value.trim())) {
    return false;
  }
  const domain = normalizeDomain(value);
  const labels = domain.split(".");
  return (
    domain.length <= MAX_DOMAIN_LENGTH &&
    labels.length > 1 &&
    labels.every((label) => dnsLabel.test(label)) &&
    !/\.\d+$/u.test(domain)
  );
}
