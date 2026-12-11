import { describe, expect, it } from 'vitest';
import { apiCacheMatcher, type RouteMatcher } from './apiCacheMatcher';

type MatchOptions = Parameters<RouteMatcher>[0];

/**
 * The matcher as sw.js gets it: Workbox writes a function matcher into the service worker with `String(fn)`,
 * so the tests rebuild it from its source. Anything it used from outside would fail here too.
 */
function relativeMatcher(base: string): (href: string, sameOrigin?: boolean) => boolean {
  const matcher = apiCacheMatcher(base);
  if (matcher instanceof RegExp)
    throw new Error('Expected a function matcher for a relative base.');
  const fromSource = new Function(`return (${String(matcher)});`)() as RouteMatcher;
  return (href, sameOrigin = true) =>
    Boolean(fromSource({ url: new URL(href), sameOrigin } as unknown as MatchOptions));
}

function absoluteMatcher(base: string): (href: string) => boolean {
  const matcher = apiCacheMatcher(base);
  if (!(matcher instanceof RegExp)) throw new Error('Expected a RegExp for an absolute base.');
  return (href) => matcher.test(href);
}

describe('apiCacheMatcher', () => {
  describe('relative base', () => {
    const matches = relativeMatcher('/api/v1');

    it.each([
      'http://localhost/api/v1/tasks/today?tz=Europe%2FParis&date=2026-12-11',
      'http://localhost/api/v1/task-lists',
      'http://localhost/api/v1/auth/me',
      'http://localhost/api/v1/assistants',
      'http://localhost/api/v1/tasks/assistant',
    ])('Matcher_ApiPath_IsCached: %s', (href) => {
      expect(matches(href)).toBe(true);
    });

    it.each([
      'http://localhost/api/v1/assistant/conversation',
      'http://localhost/api/v1/assistant/status',
      'http://localhost/api/v1/assistant/messages',
      'http://localhost/api/v1/assistant/status?x=1',
      'http://localhost/api/v1/assistant',
    ])('Matcher_AssistantPath_IsNeverCached: %s', (href) => {
      expect(matches(href)).toBe(false);
    });

    it('Matcher_OtherOriginOrPath_IsNotCached', () => {
      expect(matches('http://other.example/api/v1/tasks', false)).toBe(false);
      expect(matches('http://localhost/index.html')).toBe(false);
    });

    it('Matcher_BaseWithTrailingSlash_ExcludesAssistant', () => {
      const withSlash = relativeMatcher('/api/v1/');
      expect(withSlash('http://localhost/api/v1/tasks/completed')).toBe(true);
      expect(withSlash('http://localhost/api/v1/assistant/status')).toBe(false);
    });
  });

  describe('absolute base', () => {
    const matches = absoluteMatcher('https://api.example.com/api/v1');

    it('Matcher_ApiPath_IsCached', () => {
      expect(matches('https://api.example.com/api/v1/tasks/completed')).toBe(true);
      expect(matches('https://api.example.com/api/v1/assistants')).toBe(true);
    });

    it.each([
      'https://api.example.com/api/v1/assistant/conversation',
      'https://api.example.com/api/v1/assistant/status',
      'https://api.example.com/api/v1/assistant?x=1',
      'https://api.example.com/api/v1/assistant',
    ])('Matcher_AssistantPath_IsNeverCached: %s', (href) => {
      expect(matches(href)).toBe(false);
    });

    it('Matcher_OtherOrigin_IsNotCached', () => {
      expect(matches('https://evil.example/api/v1/tasks')).toBe(false);
    });
  });
});
