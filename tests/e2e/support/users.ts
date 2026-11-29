import { expect, type Page } from '@playwright/test';

export interface TestUser {
  email: string;
  password: string;
}

/**
 * A new, unique user for one test (no shared state between tests). The password meets SPEC 5.5:
 * 8+ characters with an uppercase letter, a lowercase letter and a digit.
 */
export function uniqueUser(): TestUser {
  const id = crypto.randomUUID();
  return {
    email: `e2e-${id}@example.test`,
    password: `E2e-${id.slice(0, 8)}-Pw1`,
  };
}

/**
 * Test setup only: registers `user` and signs in through the API (`page.request` shares the browser
 * context's cookies), so the next `page.goto` is signed in. Journeys that test registering or signing in
 * use the UI instead.
 */
export async function registerAndSignIn(page: Page, user: TestUser = uniqueUser()): Promise<TestUser> {
  const register = await page.request.post('/api/v1/auth/register', { data: user });
  expect(register.status(), 'register').toBe(200);

  const login = await page.request.post('/api/v1/auth/login?useCookies=true', { data: user });
  expect(login.status(), 'login').toBe(200);

  const me = await page.request.get('/api/v1/auth/me');
  expect(me.status(), 'GET /auth/me after login (is the auth cookie stored?)').toBe(200);
  return user;
}

/** Fills in and submits the sign-in form on `/login`. */
export async function signInViaUi(page: Page, user: TestUser): Promise<void> {
  await expect(page.getByRole('heading', { name: 'Sign in', level: 1 })).toBeVisible();
  await page.getByLabel('Email').fill(user.email);
  await page.getByLabel('Password', { exact: true }).fill(user.password);
  await page.getByRole('button', { name: 'Sign in' }).click();
}
