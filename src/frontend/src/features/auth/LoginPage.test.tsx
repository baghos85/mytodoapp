import { screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import {
  emptyOk,
  meHandler,
  problem,
  stubCaches,
  stubFetch,
  testUser,
  type StubRoutes,
} from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';

const PASSWORD = 'Secret123';

/** Signed out until the login request succeeds, then signed in (like the real cookie). */
function signInApi(loginResponse: () => Response = emptyOk, extra: StubRoutes = {}) {
  let signedIn = false;
  return stubFetch({
    'GET /auth/me': (request) => meHandler(signedIn ? testUser : null)(request),
    'POST /auth/login?useCookies=true': () => {
      const response = loginResponse();
      if (response.ok) signedIn = true;
      return response;
    },
    ...extra,
  });
}

async function renderLogin(path = '/login') {
  const result = renderRoute(path);
  await screen.findByRole('heading', { level: 1, name: 'Sign in' });
  return result;
}

async function submit(
  user: Awaited<ReturnType<typeof renderLogin>>['user'],
  email = testUser.email,
  password = PASSWORD,
) {
  if (email) await user.type(screen.getByLabelText('Email'), email);
  if (password) await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('LoginPage', () => {
  it('LoginPage_Renders_LabelledFieldsAndLinksToRegisterAndPrivacy', async () => {
    signInApi();
    await renderLogin();

    expect(screen.getByLabelText('Email')).toHaveAttribute('type', 'email');
    expect(screen.getByLabelText('Password')).toHaveAttribute('type', 'password');
    expect(screen.getByRole('link', { name: 'Create an account' })).toHaveAttribute(
      'href',
      '/register',
    );
    expect(screen.getByRole('link', { name: 'Privacy' })).toHaveAttribute('href', '/privacy');
  });

  it('LoginPage_ValidCredentials_PostsCookieLoginAndGoesToToday', async () => {
    stubCaches();
    const api = signInApi();
    const { user, router } = await renderLogin();

    await submit(user);

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
    const [login] = api.callsTo('POST /auth/login?useCookies=true');
    expect(login?.body).toEqual({ email: testUser.email, password: PASSWORD });
    expect(api.requests.some((r) => r.path.includes('useSessionCookies'))).toBe(false);
  });

  it('LoginPage_Success_DeletesServiceWorkerApiCacheOfPreviousUser', async () => {
    const caches = stubCaches();
    signInApi();
    const { user } = await renderLogin();

    await submit(user);

    await screen.findByRole('heading', { level: 1, name: 'Today' });
    expect(caches.delete).toHaveBeenCalledWith('api-v1');
  });

  it('LoginPage_SuccessWithReturnUrl_GoesToReturnUrl', async () => {
    signInApi();
    const { user, router } = await renderLogin('/login?returnUrl=%2Flists%3Fview%3Dall');

    await submit(user);

    expect(await screen.findByRole('heading', { level: 1, name: 'Lists' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/lists');
    expect(router.state.location.search).toBe('?view=all');
  });

  it.each([
    ['absolute', 'https://evil.example/today'],
    ['protocol-relative', '//evil.example/today'],
  ])('LoginPage_SuccessWith%sReturnUrl_GoesToToday', async (_name, returnUrl) => {
    signInApi();
    const { user, router } = await renderLogin(`/login?returnUrl=${encodeURIComponent(returnUrl)}`);

    await submit(user);

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
  });

  it.each([
    ['401 Failed', () => problem(401, { detail: 'Failed' }), 'Invalid email or password.'],
    [
      '401 LockedOut',
      () => problem(401, { detail: 'LockedOut' }),
      'Too many attempts. Try again in a few minutes.',
    ],
    ['429', () => problem(429), 'Too many attempts. Please wait a minute.'],
    ['500', () => problem(500), 'Something went wrong. Please try again.'],
  ])('LoginPage_%s_ShowsMessageAndStays', async (_name, response, message) => {
    stubCaches();
    signInApi(response);
    const { user, router } = await renderLogin();

    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(message);
    expect(router.state.location.pathname).toBe('/login');
    expect(screen.getByRole('button', { name: 'Sign in' })).toBeEnabled();
  });

  it('LoginPage_401_DoesNotTriggerSessionExpiredHandling', async () => {
    const caches = stubCaches();
    signInApi(() => problem(401, { detail: 'Failed' }));
    const { user, router } = await renderLogin('/login?returnUrl=%2Fupcoming');
    // The app-start `me` 401 already deleted it once; only what happens after the failed login counts.
    await waitFor(() => expect(caches.delete).toHaveBeenCalled());
    caches.delete.mockClear();

    await submit(user);

    await screen.findByRole('alert');
    expect(router.state.location.search).toBe('?returnUrl=%2Fupcoming');
    expect(caches.delete).not.toHaveBeenCalled();
  });

  it('LoginPage_EmptyFields_ShowsFieldErrorsLinkedToInputsWithoutRequest', async () => {
    const api = signInApi();
    const { user } = await renderLogin();

    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    const email = screen.getByLabelText('Email');
    expect(email).toHaveAttribute('aria-invalid', 'true');
    expect(email).toHaveAccessibleDescription('Enter your email address.');
    expect(email).toHaveFocus();
    expect(screen.getByLabelText('Password')).toHaveAccessibleDescription('Enter your password.');
    expect(api.callsTo('POST /auth/login?useCookies=true')).toHaveLength(0);
  });

  it('LoginPage_InvalidEmailFormat_ShowsEmailError', async () => {
    const api = signInApi();
    const { user } = await renderLogin();

    await submit(user, 'not-an-email');

    expect(screen.getByLabelText('Email')).toHaveAccessibleDescription(
      'Enter a valid email address.',
    );
    expect(api.callsTo('POST /auth/login?useCookies=true')).toHaveLength(0);
  });

  it('LoginPage_WhileSubmitting_DisablesButton', async () => {
    let finish: (response: Response) => void = () => undefined;
    stubFetch({
      'GET /auth/me': meHandler(null),
      'POST /auth/login?useCookies=true': () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user } = await renderLogin();

    await submit(user);

    expect(screen.getByRole('button', { name: 'Sign in' })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
    finish(problem(401, { detail: 'Failed' }));
    await screen.findByRole('alert');
  });

  it('LoginPage_Offline_ShowsConnectionMessageAndDisablesSignIn', async () => {
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    signInApi();
    await renderLogin();

    expect(screen.getByText('You need a connection to sign in.')).toBeInTheDocument();
    const button = screen.getByRole('button', { name: 'Sign in' });
    expect(button).toBeDisabled();
    expect(button).toHaveAccessibleDescription('You need a connection to sign in.');
  });

  it('LoginPage_CookieNotKept_ExplainsInsteadOfStayingSilent', async () => {
    stubCaches();
    stubFetch({
      'GET /auth/me': meHandler(null),
      'POST /auth/login?useCookies=true': emptyOk,
    });
    const { user } = await renderLogin();

    await submit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(/didn't keep the session/);
  });

  it('LoginPage_AfterAccountDeleted_ShowsStatusMessage', async () => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    const { router } = renderRoute('/privacy');
    await screen.findByRole('heading', { level: 1, name: 'Privacy' });

    await router.navigate('/login', { state: { accountDeleted: true } });

    const heading = await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    expect(
      screen.getAllByRole('status').some((s) => s.textContent === 'Your account has been deleted.'),
    ).toBe(true);
    expect(heading).toHaveAccessibleDescription('Your account has been deleted.');
    await waitFor(() => expect(heading).toHaveFocus());
  });

  it('LoginPage_AfterAccountDeleted_ClearsHistoryStateSoReloadDoesNotRepeatIt', async () => {
    stubFetch({ 'GET /auth/me': meHandler(null) });
    const { router } = renderRoute('/privacy');
    await screen.findByRole('heading', { level: 1, name: 'Privacy' });

    await router.navigate('/login?returnUrl=%2Ftoday', { state: { accountDeleted: true } });

    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    await waitFor(() => expect(router.state.location.state).toBeNull());
    expect(router.state.location.search).toBe('?returnUrl=%2Ftoday');
    // Still shown on this visit.
    expect(screen.getByText('Your account has been deleted.')).toBeInTheDocument();
  });
});
