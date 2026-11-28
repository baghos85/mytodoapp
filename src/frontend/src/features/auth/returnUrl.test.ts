import { describe, expect, it } from 'vitest';
import { loginUrlFor, safeReturnUrl } from './returnUrl';

describe('safeReturnUrl', () => {
  it.each([
    ['/today', '/today'],
    ['/lists/0193a1b2-0000-7000-8000-000000000001', '/lists/0193a1b2-0000-7000-8000-000000000001'],
    ['/upcoming?x=1#top', '/upcoming?x=1#top'],
  ])('safeReturnUrl_RelativePath_%s_IsAccepted', (value, expected) => {
    expect(safeReturnUrl(value)).toBe(expected);
  });

  it.each([
    ['null', null],
    ['empty', ''],
    ['absolute https', 'https://evil.example/today'],
    ['absolute http', 'http://evil.example'],
    ['protocol-relative', '//evil.example/today'],
    ['backslash protocol-relative', '/\\evil.example'],
    ['javascript scheme', 'javascript:alert(1)'],
    ['no leading slash', 'today'],
    ['control character', '/today\n//evil.example'],
    ['login page', '/login?returnUrl=/today'],
    ['register page', '/register'],
  ])('safeReturnUrl_%s_IsRejected', (_name, value) => {
    expect(safeReturnUrl(value)).toBeNull();
  });
});

describe('loginUrlFor', () => {
  it('loginUrlFor_ProtectedPath_EncodesItAsReturnUrl', () => {
    expect(loginUrlFor('/lists/1?status=open')).toBe(
      '/login?returnUrl=%2Flists%2F1%3Fstatus%3Dopen',
    );
  });

  it('loginUrlFor_UnsafePath_LinksToPlainLogin', () => {
    expect(loginUrlFor('//evil.example')).toBe('/login');
  });
});
