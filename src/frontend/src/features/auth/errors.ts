/** Registration worked, but the automatic sign-in after it failed (e.g. `429`). The user signs in manually. */
export class AutoSignInError extends Error {
  constructor(options?: { cause?: unknown }) {
    super('Your account was created, but signing in failed.', options);
    this.name = 'AutoSignInError';
  }
}

/**
 * Sign-in succeeded, but `GET /auth/me` still says "signed out": the browser didn't keep the cookie
 * (cookies blocked, or a non-HTTPS origin dropping the `Secure` cookie).
 */
export class SessionNotStoredError extends Error {
  constructor() {
    super('The browser did not keep the sign-in cookie.');
    this.name = 'SessionNotStoredError';
  }
}
