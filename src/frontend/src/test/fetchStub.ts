import { vi } from 'vitest';
import type { CurrentUser } from '../features/auth/types';

/** A request as the stubbed API saw it. `path` is relative to the API base URL, incl. the query string. */
export interface StubRequest {
  method: string;
  path: string;
  body: unknown;
}

export type StubHandler = (request: StubRequest) => Response | Promise<Response>;

/** Routes keyed by `"<METHOD> <path>"`, e.g. `"POST /auth/login?useCookies=true"`. */
export type StubRoutes = Record<string, StubHandler>;

const API_BASE = '/api/v1';

export const testUser: CurrentUser = {
  id: '0193a1b2-0000-7000-8000-0000000000aa',
  email: 'ada@example.com',
};

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

/** ProblemDetails response (SPEC 4.1). */
export function problem(status: number, fields: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ status, title: `Status ${status}`, ...fields }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });
}

export function noContent(): Response {
  return new Response(null, { status: 204 });
}

/** `200` with an empty body, like Identity's `register` and `login`. */
export function emptyOk(): Response {
  return new Response(null, { status: 200 });
}

/** `GET /auth/me` handler: the user, or `401` when `null` (signed out). */
export function meHandler(user: CurrentUser | null = testUser): StubHandler {
  return () => (user ? json(user) : problem(401));
}

async function readBody(init: RequestInit | undefined): Promise<unknown> {
  if (typeof init?.body !== 'string') return undefined;
  try {
    return JSON.parse(init.body);
  } catch {
    return init.body;
  }
}

/**
 * Replaces `fetch` with a small in-memory API (SPEC 10.12: no real network). Unknown routes answer `501`
 * and are listed in `unhandled`, so a test can't silently depend on a request nobody stubbed.
 * Routes can be changed while the test runs (`routes[key] = ...`).
 */
export function stubFetch(routes: StubRoutes) {
  const requests: StubRequest[] = [];
  const unhandled: string[] = [];

  const fetchMock = vi.fn<typeof fetch>(async (input, init) => {
    const url = new URL(String(input), 'http://localhost');
    const path = url.pathname.startsWith(API_BASE)
      ? `${url.pathname.slice(API_BASE.length)}${url.search}`
      : `${url.pathname}${url.search}`;
    const method = (init?.method ?? 'GET').toUpperCase();
    const request: StubRequest = { method, path, body: await readBody(init) };
    requests.push(request);

    const handler = routes[`${method} ${path}`];
    if (!handler) {
      unhandled.push(`${method} ${path}`);
      return problem(501, { detail: `No stub for ${method} ${path}` });
    }
    return handler(request);
  });
  vi.stubGlobal('fetch', fetchMock);

  return {
    fetchMock,
    routes,
    requests,
    unhandled,
    /** Requests to `"<METHOD> <path>"` so far. */
    callsTo: (key: string) => requests.filter((r) => `${r.method} ${r.path}` === key),
  };
}

/** Stand-in for the Cache API (`caches`), which jsdom doesn't have. */
export function stubCaches() {
  const deleteMock = vi.fn<(cacheName: string) => Promise<boolean>>(() => Promise.resolve(true));
  vi.stubGlobal('caches', { delete: deleteMock });
  return { delete: deleteMock };
}
