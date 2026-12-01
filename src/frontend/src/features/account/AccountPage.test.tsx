import { act, screen, waitFor, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { queryKeys } from '../../shared/api/queryKeys';
import {
  meHandler,
  noContent,
  problem,
  stubCaches,
  stubFetch,
  testUser,
  type StubRoutes,
} from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';

const WARNING =
  "This permanently deletes your account, all your lists and all your tasks. This can't be undone.";

/** Signed in until a `204` from logout or account deletion ends the session (like the real cookie). */
function accountApi(extra: StubRoutes = {}) {
  let signedIn = true;
  const routes: StubRoutes = {
    'GET /auth/me': (request) => meHandler(signedIn ? testUser : null)(request),
    ...extra,
  };
  for (const key of ['POST /auth/logout', 'DELETE /auth/me']) {
    const handler = routes[key];
    if (!handler) continue;
    routes[key] = async (request) => {
      const response = await handler(request);
      if (response.status === 204) signedIn = false;
      return response;
    };
  }
  return stubFetch(routes);
}

async function renderAccount() {
  const result = renderRoute('/account');
  await screen.findByRole('heading', { level: 1, name: 'Account' });
  // Data another feature cached for this user (must be gone after the session ends).
  result.queryClient.setQueryData(queryKeys.lists.all, { items: [{ id: '1', name: 'Inbox' }] });
  return result;
}

function main() {
  return within(screen.getByRole('main'));
}

async function openDeleteDialog(user: Awaited<ReturnType<typeof renderAccount>>['user']) {
  await user.click(main().getByRole('button', { name: 'Delete my account' }));
  return screen.getByRole('dialog', { name: 'Delete your account?' });
}

/** Only "signed out" may be left in the query cache. */
function expectNoUserDataCached(
  queryClient: Awaited<ReturnType<typeof renderAccount>>['queryClient'],
) {
  const queries = queryClient.getQueryCache().getAll();
  expect(queries.map((q) => q.queryKey)).toEqual([queryKeys.me]);
  expect(queryClient.getQueryData(queryKeys.me)).toBeNull();
  expect(queryClient.getMutationCache().getAll()).toHaveLength(0);
}

describe('AccountPage', () => {
  it('AccountPage_SignedIn_ShowsEmailSignOutPrivacyAndDangerZone', async () => {
    accountApi();
    await renderAccount();

    expect(main().getByText(testUser.email)).toBeInTheDocument();
    expect(main().getByRole('button', { name: 'Sign out' })).toBeEnabled();
    expect(main().getByRole('link', { name: 'Privacy notice' })).toHaveAttribute(
      'href',
      '/privacy',
    );
    expect(main().getByRole('heading', { level: 2, name: 'Danger zone' })).toBeInTheDocument();
    expect(main().getByRole('button', { name: 'Delete my account' })).toBeEnabled();
  });

  it('AccountPage_SignOut_LogsOutClearsAllCachedDataAndGoesToLogin', async () => {
    const caches = stubCaches();
    const api = accountApi({ 'POST /auth/logout': noContent });
    const { user, router, queryClient } = await renderAccount();

    await user.click(main().getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(router.state.location.search).toBe('');
    expect(api.callsTo('POST /auth/logout')).toHaveLength(1);
    await waitFor(() => expect(caches.delete).toHaveBeenCalledWith('api-v1'));
    expectNoUserDataCached(queryClient);
  });

  it('AccountPage_SignOutWithRequestInFlight_CancelsItAndStartsNewApiCacheSession', async () => {
    const caches = stubCaches();
    accountApi({ 'POST /auth/logout': noContent });
    const { user, queryClient } = await renderAccount();
    let inFlight: AbortSignal | undefined;
    const pending = queryClient
      .fetchQuery({
        queryKey: queryKeys.tasks.completed,
        queryFn: ({ signal }) => {
          inFlight = signal;
          return new Promise<never>(() => undefined);
        },
      })
      .catch((e: unknown) => e);

    await user.click(main().getByRole('button', { name: 'Sign out' }));

    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    expect(inFlight?.aborted).toBe(true);
    await expect(pending).resolves.toBeInstanceOf(Error);
    // A new API cache session first, so a late service worker write can't land in api-v1 (#66, ADR-028).
    await waitFor(() => expect(caches.delete).toHaveBeenCalledWith('api-v1'));
    expect(caches.delete.mock.calls.every(([name]) => name === 'api-v1')).toBe(true);
    expect(caches.open).toHaveBeenCalledWith('api-v1-session');
    expectNoUserDataCached(queryClient);
  });

  it('DeleteAccount_204WithRequestInFlight_CancelsItAndStartsNewApiCacheSession', async () => {
    const caches = stubCaches();
    accountApi({ 'DELETE /auth/me': noContent });
    const { user, queryClient } = await renderAccount();
    let inFlight: AbortSignal | undefined;
    void queryClient
      .fetchQuery({
        queryKey: queryKeys.tasks.completed,
        queryFn: ({ signal }) => {
          inFlight = signal;
          return new Promise<never>(() => undefined);
        },
      })
      .catch(() => undefined);
    const dialog = await openDeleteDialog(user);

    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    await screen.findByRole('heading', { level: 1, name: 'Sign in' });
    expect(inFlight?.aborted).toBe(true);
    await waitFor(() => expect(caches.delete).toHaveBeenCalledWith('api-v1'));
    expect(caches.open).toHaveBeenCalledWith('api-v1-session');
    expectNoUserDataCached(queryClient);
  });

  it('AccountPage_SignOutFails_ShowsErrorToastAndKeepsData', async () => {
    const caches = stubCaches();
    accountApi({ 'POST /auth/logout': () => problem(500) });
    const { user, router, queryClient } = await renderAccount();

    await user.click(main().getByRole('button', { name: 'Sign out' }));

    expect(await screen.findByText("Couldn't sign out. Please try again.")).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/account');
    expect(caches.delete).not.toHaveBeenCalled();
    expect(queryClient.getQueryData(queryKeys.me)).toEqual(testUser);
  });

  it('AccountPage_Offline_DisablesSignOutAndDeleteWithReason', async () => {
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    accountApi();
    await renderAccount();

    expect(main().getByRole('button', { name: 'Sign out' })).toBeDisabled();
    const deleteButton = main().getByRole('button', { name: 'Delete my account' });
    expect(deleteButton).toBeDisabled();
    expect(deleteButton).toHaveAccessibleDescription(
      'You need a connection to delete your account.',
    );
  });
});

describe('DeleteAccountDialog', () => {
  it('DeleteAccountDialog_Opened_ShowsWarningAndDisablesDeleteUntilPasswordEntered', async () => {
    accountApi();
    const { user } = await renderAccount();

    const dialog = await openDeleteDialog(user);

    expect(within(dialog).getByText(WARNING)).toBeInTheDocument();
    const confirm = within(dialog).getByRole('button', { name: 'Delete my account' });
    expect(confirm).toBeDisabled();

    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');

    expect(confirm).toBeEnabled();
  });

  it('DeleteAccountDialog_Opened_HasHiddenUsernameFieldForPasswordManagers', async () => {
    accountApi();
    const { user } = await renderAccount();

    const dialog = await openDeleteDialog(user);

    const username = dialog.querySelector('input[name="username"]');
    expect(username).toHaveAttribute('autocomplete', 'username');
    expect(username).toHaveAttribute('tabindex', '-1');
    expect(username).toHaveAttribute('readonly');
    expect(username).toHaveValue(testUser.email);
    expect(username?.closest('[aria-hidden="true"]')).not.toBeNull();
    // Not announced: the only textbox screen readers see is the password field.
    expect(within(dialog).queryAllByRole('textbox')).toHaveLength(0);
    expect(within(dialog).getByLabelText('Password')).toHaveAttribute(
      'autocomplete',
      'current-password',
    );
    // Before the password field in document order, as password managers expect.
    const password = within(dialog).getByLabelText('Password');
    expect(
      username && username.compareDocumentPosition(password) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
  });

  it('DeleteAccountDialog_IncorrectPassword_ShowsErrorAtPasswordField', async () => {
    const caches = stubCaches();
    const api = accountApi({
      'DELETE /auth/me': () => problem(400, { errors: { password: ['Incorrect password.'] } }),
    });
    const { user, router } = await renderAccount();
    const dialog = await openDeleteDialog(user);

    await user.type(within(dialog).getByLabelText('Password'), 'Wrong123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    const password = within(dialog).getByLabelText('Password');
    expect(await within(dialog).findByRole('alert')).toHaveTextContent('Incorrect password.');
    expect(password).toHaveAttribute('aria-invalid', 'true');
    expect(password).toHaveAccessibleDescription('Incorrect password.');
    expect(api.callsTo('DELETE /auth/me')[0]?.body).toEqual({ password: 'Wrong123' });
    expect(router.state.location.pathname).toBe('/account');
    expect(caches.delete).not.toHaveBeenCalled();
  });

  it('DeleteAccountDialog_WhileSubmitting_DisablesDelete', async () => {
    let finish: (response: Response) => void = () => undefined;
    accountApi({
      'DELETE /auth/me': () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user } = await renderAccount();
    const dialog = await openDeleteDialog(user);
    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');

    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    expect(within(dialog).getByRole('button', { name: 'Delete my account' })).toHaveAttribute(
      'aria-disabled',
      'true',
    );
    await act(async () => finish(problem(400, { errors: { password: ['Incorrect password.'] } })));
  });

  it('DeleteAccountDialog_CancelledAndReopenedWhilePending_SendsOneDeleteAndShowsResult', async () => {
    let finish: (response: Response) => void = () => undefined;
    const api = accountApi({
      'DELETE /auth/me': () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user } = await renderAccount();
    const dialog = await openDeleteDialog(user);
    await user.type(within(dialog).getByLabelText('Password'), 'Wrong123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));
    await waitFor(() => expect(api.callsTo('DELETE /auth/me')).toHaveLength(1));

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    const reopened = await openDeleteDialog(user);
    await user.type(within(reopened).getByLabelText('Password'), 'Secret123{Enter}');
    await act(async () => finish(problem(400, { errors: { password: ['Incorrect password.'] } })));

    expect(await within(reopened).findByRole('alert')).toHaveTextContent('Incorrect password.');
    expect(api.callsTo('DELETE /auth/me')).toHaveLength(1);
  });

  it('DeleteAccountDialog_FailsWhileClosed_ForgetsPasswordAndError', async () => {
    let finish: (response: Response) => void = () => undefined;
    const api = accountApi({
      'DELETE /auth/me': () =>
        new Promise<Response>((resolve) => {
          finish = resolve;
        }),
    });
    const { user, queryClient } = await renderAccount();
    const defaults = queryClient.getDefaultOptions();
    queryClient.setDefaultOptions({ ...defaults, mutations: { ...defaults.mutations, gcTime: 0 } });
    const dialog = await openDeleteDialog(user);
    await user.type(within(dialog).getByLabelText('Password'), 'Wrong123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));
    await waitFor(() => expect(api.callsTo('DELETE /auth/me')).toHaveLength(1));
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    await act(async () => finish(problem(400, { errors: { password: ['Incorrect password.'] } })));

    // Nothing observes the failed delete, so the cache drops it and its password.
    await waitFor(() => expect(queryClient.getMutationCache().getAll()).toHaveLength(0));
    const reopened = await openDeleteDialog(user);
    expect(within(reopened).queryByRole('alert')).not.toBeInTheDocument();
  }, 15_000); // longer than `waitFor`, so a failure shows its assertion

  it('DeleteAccountDialog_204_ClearsAllCachedDataAndGoesToLoginWithMessage', async () => {
    const caches = stubCaches();
    const api = accountApi({ 'DELETE /auth/me': noContent });
    const { user, router, queryClient } = await renderAccount();
    const dialog = await openDeleteDialog(user);

    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    expect(await screen.findByRole('heading', { level: 1, name: 'Sign in' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/login');
    expect(screen.getByText('Your account has been deleted.')).toBeInTheDocument();
    expect(api.callsTo('DELETE /auth/me')).toHaveLength(1);
    await waitFor(() => expect(caches.delete).toHaveBeenCalledWith('api-v1'));
    expectNoUserDataCached(queryClient);
    expect(screen.queryByText(testUser.email)).not.toBeInTheDocument();
  });

  it('DeleteAccountDialog_429_ShowsTooManyAttempts', async () => {
    accountApi({ 'DELETE /auth/me': () => problem(429) });
    const { user } = await renderAccount();
    const dialog = await openDeleteDialog(user);

    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    expect(await within(dialog).findByRole('alert')).toHaveTextContent(
      'Too many attempts. Please wait a minute.',
    );
  });

  it('DeleteAccountDialog_409_StaysOpenSignedInWithConflictMessage', async () => {
    accountApi({
      'DELETE /auth/me': () => problem(409, { detail: 'Server text is not shown.' }),
    });
    const { user, router } = await renderAccount();
    const dialog = await openDeleteDialog(user);

    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }));

    const alert = await within(dialog).findByRole('alert');
    expect(alert.textContent).toBe('This changed on another device. Please check and try again.');
    expect(dialog).toHaveAttribute('open');
    expect(router.state.location.pathname).toBe('/account');
    const confirm = within(dialog).getByRole('button', { name: 'Delete my account' });
    expect(confirm).toBeEnabled();
    expect(confirm).not.toHaveAttribute('aria-disabled');
  });

  it('DeleteAccountDialog_GoesOffline_DisablesDelete', async () => {
    accountApi();
    const { user } = await renderAccount();
    const dialog = await openDeleteDialog(user);
    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');

    act(() => {
      vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
      window.dispatchEvent(new Event('offline'));
    });

    expect(within(dialog).getByRole('button', { name: 'Delete my account' })).toBeDisabled();
    expect(
      within(dialog).getByText('You need a connection to delete your account.'),
    ).toBeInTheDocument();
  });

  it('DeleteAccountDialog_Escape_ClosesClearsPasswordAndReturnsFocus', async () => {
    accountApi();
    const { user } = await renderAccount();
    const opener = main().getByRole('button', { name: 'Delete my account' });
    const dialog = await openDeleteDialog(user);
    expect(dialog.contains(document.activeElement)).toBe(true);
    await user.type(within(dialog).getByLabelText('Password'), 'Secret123');

    await user.keyboard('{Escape}');

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
    const reopened = await openDeleteDialog(user);
    expect(within(reopened).getByLabelText('Password')).toHaveValue('');
  });

  it('DeleteAccountDialog_Cancel_ClosesAndReturnsFocus', async () => {
    accountApi();
    const { user } = await renderAccount();
    const opener = main().getByRole('button', { name: 'Delete my account' });
    const dialog = await openDeleteDialog(user);

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }));

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });
});
