import { vi } from 'vitest';

function keyOf(request: RequestInfo | URL): string {
  const url =
    typeof request === 'string' ? request : request instanceof URL ? request.href : request.url;
  const { pathname, search } = new URL(url, 'http://localhost/');
  return `${pathname}${search}`;
}

/** In-memory `Cache`: enough of it for `clearClientData` and the service worker plugin. */
export class FakeCache {
  readonly entries = new Map<string, Response>();

  match = vi.fn(async (request: RequestInfo | URL): Promise<Response | undefined> => {
    return this.entries.get(keyOf(request))?.clone();
  });

  put = vi.fn(async (request: RequestInfo | URL, response: Response): Promise<void> => {
    this.entries.set(keyOf(request), response.clone());
  });

  delete = vi.fn(async (request: RequestInfo | URL): Promise<boolean> => {
    return this.entries.delete(keyOf(request));
  });

  /** Paths (with query) of the stored entries. */
  paths(): string[] {
    return [...this.entries.keys()];
  }
}

/**
 * In-memory stand-in for the Cache API (`caches`), which jsdom doesn't have. Every method is a `vi.fn`, so
 * tests can assert calls or make one reject.
 */
export function createFakeCaches() {
  const stores = new Map<string, FakeCache>();
  const fake = {
    stores,
    open: vi.fn(async (cacheName: string): Promise<FakeCache> => {
      let cache = stores.get(cacheName);
      if (!cache) {
        cache = new FakeCache();
        stores.set(cacheName, cache);
      }
      return cache;
    }),
    has: vi.fn(async (cacheName: string): Promise<boolean> => stores.has(cacheName)),
    delete: vi.fn(async (cacheName: string): Promise<boolean> => stores.delete(cacheName)),
    match: vi.fn(
      async (
        request: RequestInfo | URL,
        options?: MultiCacheQueryOptions,
      ): Promise<Response | undefined> => {
        const names = options?.cacheName ? [options.cacheName] : [...stores.keys()];
        for (const name of names) {
          const response = await stores.get(name)?.match(request);
          if (response) return response;
        }
        return undefined;
      },
    ),
    keys: vi.fn(async (): Promise<string[]> => [...stores.keys()]),
  };
  return fake;
}

export type FakeCaches = ReturnType<typeof createFakeCaches>;
