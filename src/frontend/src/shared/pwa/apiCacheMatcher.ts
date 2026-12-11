import type { RuntimeCaching } from 'workbox-build';

export type RouteMatcher = Extract<RuntimeCaching['urlPattern'], (...args: never[]) => unknown>;

/** API path segment the service worker must never cache (SPEC 11.13): conversation, status and the stream. */
export const ASSISTANT_SEGMENT = 'assistant';

function escapeRegExp(value: string): string {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/**
 * Workbox route for the read-only offline cache `api-v1` (SPEC 7.5, 10.8), built from VITE_API_BASE_URL so
 * the API path is never hard-coded twice. A relative base matches same-origin requests only; an absolute
 * base matches exactly that origin and path. Assistant paths (`<base>/assistant` and below) never match,
 * so the service worker doesn't cache them (SPEC 11.13).
 */
export function apiCacheMatcher(apiBaseUrl: string): RegExp | RouteMatcher {
  const base = apiBaseUrl.replace(/\/+$/, '');
  if (/^https?:\/\//.test(base)) {
    // Workbox tests a RegExp against the full URL (with query and hash).
    return new RegExp(`^${escapeRegExp(base)}/(?!${ASSISTANT_SEGMENT}(?:[/?#]|$))`);
  }
  // Workbox writes the matcher into sw.js with String(fn), so a closure over `base` would be lost.
  // Build the function from source instead, with the prefixes as literals. Build time only.
  const prefix = JSON.stringify(`${base}/`);
  const assistant = JSON.stringify(`${base}/${ASSISTANT_SEGMENT}`);
  return new Function(
    '{ url, sameOrigin }',
    `const p = url.pathname;
return sameOrigin && p.startsWith(${prefix}) && p !== ${assistant} && !p.startsWith(${assistant} + "/");`,
  ) as RouteMatcher;
}
