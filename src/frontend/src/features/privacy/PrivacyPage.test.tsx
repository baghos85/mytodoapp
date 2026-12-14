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
    ['SignedOut', null, 'Sign in'],
    ['SignedIn', testUser, 'Back to Today'],
  ])('PrivacyPage_%s_HasNoBracketedPlaceholder', async (_state, user, link) => {
    // SPEC 11.15: a bracketed part ("[confirm at deployment: ...]", "[How long ...]") is a placeholder that
    // must be verified first; none is ever published. Any bracket on the page fails.
    stubFetch({ 'GET /auth/me': meHandler(user) });
    await renderPrivacy();
    await screen.findByRole('link', { name: link });

    expect(screen.getByRole('article')).toHaveTextContent(/\w/);
    expect(document.body.textContent).not.toMatch(/[[\]]/);
  });

  it('PrivacyPage_Content_DoesNotClaimAzureHostingBeforeItIsVerified', async () => {
    // SPEC 11.15: "Anthropic operates it on Microsoft Azure infrastructure" is qualified by a bracket that asks for
    // confirmation, so the sentence stays off the page (also without its bracket) until step 11 (#116) verifies it
    // and removes this test.
    stubFetch({ 'GET /auth/me': meHandler(null) });
    await renderPrivacy();

    expect(screen.getByRole('article')).toHaveTextContent(/\w/);
    expect(document.body).not.toHaveTextContent(/operates it on Microsoft Azure/);
  });

  it.each([
    ['what is stored', /Your email address/],
    ['password hash only', /A hash of your password\. Your password itself is never stored\./],
    ['lists and tasks', /list names, task titles, notes, due dates, priorities/],
    ['cookie', /strictly necessary\. There are no\s+tracking or analytics cookies/],
    ['why', /not sold or used for\s+advertising or analytics/],
    [
      'shared only with the AI provider',
      /shared only with the AI provider, and only if you use the\s+assistant/,
    ],
    ['where', /Microsoft Azure, in the EU region France Central/],
    [
      'where: assistant outside the EU',
      /AI assistant, what it\s+sends may be processed outside the EU/,
    ],
    [
      'assistant: what is sent',
      /lists and tasks the assistant looks up .*not the notes of your tasks/,
    ],
    ['assistant: outside the EU', /The processing may take place outside the EU\./],
    ['assistant: never sent', /Your email address and\s+password are never sent/],
    ['assistant: flagged content', /content that its safety systems flag, for review/],
    ['assistant: stored by us', /last 50 messages and your monthly usage in Azure, France Central/],
    ['assistant: provider copies', /does not delete copies the AI provider may still keep/],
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
