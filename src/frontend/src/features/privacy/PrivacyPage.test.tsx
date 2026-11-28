import { screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { meHandler, stubFetch, testUser } from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';

async function renderPrivacy() {
  const result = renderRoute('/privacy');
  await screen.findByRole('heading', { level: 1, name: 'Privacy' });
  return result;
}

describe('PrivacyPage', () => {
  it('PrivacyPage_SignedOut_IsReachableAndLinksToSignIn', async () => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    const { router } = await renderPrivacy();

    expect(router.state.location.pathname).toBe('/privacy');
    expect(await screen.findByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/login');
  });

  it('PrivacyPage_SignedIn_IsReachableAndLinksBackToToday', async () => {
    stubFetch({ 'GET /auth/me': meHandler(testUser) });
    const { router } = await renderPrivacy();

    expect(router.state.location.pathname).toBe('/privacy');
    expect(await screen.findByRole('link', { name: 'Back to Today' })).toHaveAttribute(
      'href',
      '/today',
    );
  });

  it.each([
    ['what is stored', /Your email address/],
    ['password hash only', /A hash of your password\. Your password itself is never stored\./],
    ['lists and tasks', /list names, task titles, notes, due dates, priorities/],
    ['cookie', /strictly necessary\. There are no\s+tracking or analytics cookies/],
    ['why', /not shared, sold, or\s+used for advertising or analytics/],
    ['where', /Microsoft Azure, in the EU region France Central/],
    ['retention', /backups are deleted automatically within about 14 days/],
    ['logs content', /no email addresses and no task or list content/],
    ['logs retention', /Logs are kept for 30 days/],
    ['how to delete', /Delete my account.*confirm with your\s+password/],
    ['export', /Data export is not available yet/],
  ])('PrivacyPage_Content_Covers_%s', async (_topic, text) => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    await renderPrivacy();

    expect(screen.getByRole('article')).toHaveTextContent(text);
  });
});
