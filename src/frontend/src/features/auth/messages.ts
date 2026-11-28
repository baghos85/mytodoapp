import { ApiError, NetworkError } from '../../shared/api/errors';
import { AutoSignInError, SessionNotStoredError } from './errors';

/** Shown on sign-in and register while offline (SPEC 6.5). */
export const OFFLINE_SIGN_IN_MESSAGE = 'You need a connection to sign in.';
export const TOO_MANY_ATTEMPTS_MESSAGE = 'Too many attempts. Please wait a minute.';
export const PASSWORD_RULES =
  'At least 8 characters, with an uppercase letter, a lowercase letter and a digit.';
export const DUPLICATE_EMAIL_MESSAGE = 'An account with this email already exists.';

const GENERIC_MESSAGE = 'Something went wrong. Please try again.';

/** Same rule as the server's basic check (SPEC 5.5); the server stays the authority. */
const EMAIL_PATTERN = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;
const EMAIL_MAX_LENGTH = 256;

export function validateEmail(email: string): string | undefined {
  if (!email) return 'Enter your email address.';
  if (email.length > EMAIL_MAX_LENGTH || !EMAIL_PATTERN.test(email)) {
    return 'Enter a valid email address.';
  }
  return undefined;
}

/** Errors that are the same for every auth form. */
function commonMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 429) return TOO_MANY_ATTEMPTS_MESSAGE;
  if (error instanceof NetworkError) {
    return error.kind === 'timeout'
      ? 'The server took too long to respond. Please try again.'
      : "Couldn't reach the server. Check your connection and try again.";
  }
  if (error instanceof SessionNotStoredError) {
    return "You're signed in, but this browser didn't keep the session. Allow cookies for this site and try again.";
  }
  return GENERIC_MESSAGE;
}

/** Sign-in failure → message (SPEC 6.3). `401 Failed` stays generic: never say which part was wrong. */
export function loginErrorMessage(error: unknown): string {
  if (error instanceof ApiError && error.status === 401) {
    return error.detail === 'LockedOut'
      ? 'Too many attempts. Try again in a few minutes.'
      : 'Invalid email or password.';
  }
  return commonMessage(error);
}

export interface RegisterErrors {
  email?: string;
  password?: string;
  /** Not tied to one field. */
  form?: string;
}

const EMAIL_ERROR_CODES = new Set(['DuplicateUserName', 'DuplicateEmail']);
const INVALID_EMAIL_CODES = new Set(['InvalidEmail', 'InvalidUserName']);

/**
 * Register failure → messages at the relevant field (SPEC 4.4, 6.3). `errors` keys are Identity error
 * codes; password codes (`PasswordTooShort`, `PasswordRequiresDigit`, ...) show the server's text at the
 * password field.
 */
export function registerErrors(error: unknown): RegisterErrors {
  if (error instanceof AutoSignInError) {
    return { form: "Your account was created, but we couldn't sign you in." };
  }
  if (!(error instanceof ApiError) || error.status !== 400 || !error.errors) {
    return { form: commonMessage(error) };
  }

  const result: RegisterErrors = {};
  const passwordMessages: string[] = [];
  for (const [code, messages] of Object.entries(error.errors)) {
    if (EMAIL_ERROR_CODES.has(code)) result.email = DUPLICATE_EMAIL_MESSAGE;
    else if (INVALID_EMAIL_CODES.has(code)) result.email ??= 'Enter a valid email address.';
    else if (code.startsWith('Password') || code === 'password') passwordMessages.push(...messages);
    else if (code === 'email') result.email ??= messages[0] ?? 'Enter a valid email address.';
    else result.form ??= messages[0] ?? GENERIC_MESSAGE;
  }
  if (passwordMessages.length > 0) result.password = passwordMessages.join(' ');
  if (!result.email && !result.password && !result.form) result.form = GENERIC_MESSAGE;
  return result;
}
