import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { emptyOk, meHandler, problem, stubFetch, testUser } from '../../test/fetchStub';
import { renderRoute } from '../../test/renderWithProviders';

const PASSWORD = 'Secret123';
const RULES = 'At least 8 characters, with an uppercase letter, a lowercase letter and a digit.';

function registerApi(registerResponse: () => Response = emptyOk, loginResponse = emptyOk) {
  let signedIn = false;
  return stubFetch({
    'GET /auth/me': (request) => meHandler(signedIn ? testUser : null)(request),
    'POST /auth/register': registerResponse,
    'POST /auth/login?useCookies=true': () => {
      const response = loginResponse();
      if (response.ok) signedIn = true;
      return response;
    },
  });
}

async function renderRegister() {
  const result = renderRoute('/register');
  await screen.findByRole('heading', { level: 1, name: 'Create account' });
  return result;
}

async function fillAndSubmit(
  user: Awaited<ReturnType<typeof renderRegister>>['user'],
  { email = testUser.email, password = PASSWORD, confirm = PASSWORD } = {},
) {
  if (email) await user.type(screen.getByLabelText('Email'), email);
  if (password) await user.type(screen.getByLabelText('Password'), password);
  if (confirm) await user.type(screen.getByLabelText('Confirm password'), confirm);
  await user.click(screen.getByRole('button', { name: 'Create account' }));
}

describe('RegisterPage', () => {
  it('RegisterPage_Renders_PasswordRulesAsHelperTextAndPrivacySentence', async () => {
    registerApi();
    await renderRegister();

    expect(screen.getByLabelText('Password')).toHaveAccessibleDescription(RULES);
    expect(
      screen.getByText(
        /By creating an account you agree that we store your data as described in the/,
      ),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Privacy notice' })).toHaveAttribute(
      'href',
      '/privacy',
    );
    expect(screen.getByRole('link', { name: 'Sign in' })).toHaveAttribute('href', '/login');
  });

  it('RegisterPage_Success_RegistersThenSignsInAndGoesToToday', async () => {
    const api = registerApi();
    const { user, router } = await renderRegister();

    await fillAndSubmit(user);

    expect(await screen.findByRole('heading', { level: 1, name: 'Today' })).toBeInTheDocument();
    expect(router.state.location.pathname).toBe('/today');
    expect(api.callsTo('POST /auth/register')[0]?.body).toEqual({
      email: testUser.email,
      password: PASSWORD,
    });
    expect(api.callsTo('POST /auth/login?useCookies=true')[0]?.body).toEqual({
      email: testUser.email,
      password: PASSWORD,
    });
  });

  it('RegisterPage_PasswordsDontMatch_ShowsErrorAtConfirmWithoutRequest', async () => {
    const api = registerApi();
    const { user } = await renderRegister();

    await fillAndSubmit(user, { confirm: 'Secret124' });

    const confirm = screen.getByLabelText('Confirm password');
    expect(confirm).toHaveAttribute('aria-invalid', 'true');
    expect(confirm).toHaveAccessibleDescription("The passwords don't match.");
    expect(confirm).toHaveFocus();
    expect(api.callsTo('POST /auth/register')).toHaveLength(0);
  });

  it.each(['DuplicateUserName', 'DuplicateEmail'])(
    'RegisterPage_%s_ShowsExistsMessageAtEmailField',
    async (code) => {
      registerApi(() =>
        problem(400, { errors: { [code]: [`Username '${testUser.email}' is already taken.`] } }),
      );
      const { user, router } = await renderRegister();

      await fillAndSubmit(user);

      const email = screen.getByLabelText('Email');
      expect(await screen.findByText('An account with this email already exists.')).toBeVisible();
      expect(email).toHaveAccessibleDescription('An account with this email already exists.');
      expect(email).toHaveFocus();
      expect(router.state.location.pathname).toBe('/register');
    },
  );

  it('RegisterPage_PasswordRuleErrors_ShowsServerMessagesAtPasswordField', async () => {
    registerApi(() =>
      problem(400, {
        errors: {
          PasswordRequiresDigit: ["Passwords must have at least one digit ('0'-'9')."],
          PasswordRequiresUpper: ["Passwords must have at least one uppercase ('A'-'Z')."],
        },
      }),
    );
    const { user } = await renderRegister();

    await fillAndSubmit(user, { password: 'secretpw', confirm: 'secretpw' });

    const password = screen.getByLabelText('Password');
    await screen.findByText(/at least one digit/);
    expect(password).toHaveAttribute('aria-invalid', 'true');
    expect(password).toHaveAccessibleDescription(
      `${RULES} Passwords must have at least one digit ('0'-'9'). Passwords must have at least one uppercase ('A'-'Z').`,
    );
  });

  it('RegisterPage_429_ShowsTooManyAttempts', async () => {
    registerApi(() => problem(429));
    const { user } = await renderRegister();

    await fillAndSubmit(user);

    expect(await screen.findByRole('alert')).toHaveTextContent(
      'Too many attempts. Please wait a minute.',
    );
  });

  it('RegisterPage_AutoSignInFails_ExplainsAndLinksToSignIn', async () => {
    registerApi(emptyOk, () => problem(429));
    const { user, router } = await renderRegister();

    await fillAndSubmit(user);

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent("Your account was created, but we couldn't sign you in.");
    expect(router.state.location.pathname).toBe('/register');
  });

  it('RegisterPage_Offline_ShowsConnectionMessageAndDisablesSubmit', async () => {
    vi.spyOn(navigator, 'onLine', 'get').mockReturnValue(false);
    registerApi();
    await renderRegister();

    expect(screen.getByText('You need a connection to sign in.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create account' })).toBeDisabled();
  });
});
