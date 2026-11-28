/** Pages a `returnUrl` must never point back to (they would only redirect again). */
const AUTH_PAGES = ['/login', '/register'];

/**
 * `returnUrl` after sign-in (SPEC 6.1): accepted only if it is a relative path on this origin, so it can't
 * be used as an open redirect. Rejects absolute URLs (`https://...`), protocol-relative ones (`//host`,
 * and `/\host`, which browsers treat the same way) and control characters. Returns `null` when rejected.
 */
export function safeReturnUrl(value: string | null | undefined): string | null {
  if (!value || !value.startsWith('/')) return null;
  if (value.startsWith('//') || value.startsWith('/\\')) return null;
  // eslint-disable-next-line no-control-regex -- rejecting control characters is the point.
  if (/[\u0000-\u001f\u007f]/.test(value)) return null;
  const path = value.split(/[?#]/, 1)[0] ?? '';
  if (AUTH_PAGES.includes(path)) return null;
  return value;
}

/** `/login?returnUrl=<current path>` for a signed-out visitor of a protected page. */
export function loginUrlFor(pathWithSearch: string): string {
  const returnUrl = safeReturnUrl(pathWithSearch);
  return returnUrl ? `/login?returnUrl=${encodeURIComponent(returnUrl)}` : '/login';
}
