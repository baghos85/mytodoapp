import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { Link } from 'react-router';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import formStyles from '../../shared/ui/Form.module.css';
import { TextField } from '../../shared/ui/TextField';
import styles from './AuthPage.module.css';
import { AutoSignInError } from './errors';
import { useRegister } from './hooks';
import {
  OFFLINE_SIGN_IN_MESSAGE,
  PASSWORD_RULES,
  registerErrors,
  validateEmail,
  type RegisterErrors,
} from './messages';

interface FieldErrors extends RegisterErrors {
  confirmPassword?: string;
}

/**
 * Create account (SPEC 6.3): signs in automatically afterwards; the route guard then goes to `/today`.
 * Password rules are checked by the server; confirm-password is a client-side check only.
 */
export function RegisterPage() {
  const online = useOnlineStatus();
  const registerMutation = useRegister();
  const offlineNoteId = useId();
  const emailRef = useRef<HTMLInputElement>(null);
  const passwordRef = useRef<HTMLInputElement>(null);
  const confirmRef = useRef<HTMLInputElement>(null);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [clientErrors, setClientErrors] = useState<FieldErrors>({});

  const serverErrors: RegisterErrors = registerMutation.isError
    ? registerErrors(registerMutation.error)
    : {};
  const errors: FieldErrors = { ...serverErrors, ...stripEmpty(clientErrors) };

  // Server field errors: move focus to the field, like client-side ones.
  const { error } = registerMutation;
  useEffect(() => {
    if (!error) return;
    const fields = registerErrors(error);
    if (fields.email) emailRef.current?.focus();
    else if (fields.password) passwordRef.current?.focus();
  }, [error]);

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const trimmedEmail = email.trim();
    const next: FieldErrors = {
      email: validateEmail(trimmedEmail),
      password: password ? undefined : 'Enter a password.',
      confirmPassword:
        password && confirmPassword !== password ? "The passwords don't match." : undefined,
    };
    if (password && !confirmPassword) next.confirmPassword = 'Enter the password again.';
    setClientErrors(next);
    if (next.email) emailRef.current?.focus();
    else if (next.password) passwordRef.current?.focus();
    else if (next.confirmPassword) confirmRef.current?.focus();
    else registerMutation.mutate({ email: trimmedEmail, password });
  };

  return (
    <div className={styles.page}>
      <p className={styles.brand}>MyTodoApp</p>
      <h1>Create account</h1>
      {!online && (
        <p id={offlineNoteId} className={formStyles.note}>
          {OFFLINE_SIGN_IN_MESSAGE}
        </p>
      )}
      <form className={formStyles.form} noValidate onSubmit={handleSubmit}>
        {errors.form && (
          <p role="alert" className={formStyles.formError}>
            {errors.form}
            {registerMutation.error instanceof AutoSignInError && (
              <>
                {' '}
                <Link to="/login">Sign in</Link>
              </>
            )}
          </p>
        )}
        <TextField
          ref={emailRef}
          label="Email"
          type="email"
          name="email"
          autoComplete="email"
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          error={errors.email}
        />
        <TextField
          ref={passwordRef}
          label="Password"
          type="password"
          name="password"
          autoComplete="new-password"
          hint={PASSWORD_RULES}
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.password}
        />
        <TextField
          ref={confirmRef}
          label="Confirm password"
          type="password"
          name="confirmPassword"
          autoComplete="new-password"
          value={confirmPassword}
          onChange={(e) => setConfirmPassword(e.target.value)}
          error={errors.confirmPassword}
        />
        <Button
          type="submit"
          className={formStyles.fullWidth}
          loading={registerMutation.isPending}
          disabled={!online}
          aria-describedby={online ? undefined : offlineNoteId}
        >
          Create account
        </Button>
      </form>
      <p className={formStyles.muted}>
        By creating an account you agree that we store your data as described in the{' '}
        <Link to="/privacy">Privacy notice</Link>.
      </p>
      <p>
        Already have an account?{' '}
        <Link to="/login" className={styles.link}>
          Sign in
        </Link>
      </p>
    </div>
  );
}

/** Drops `undefined` entries so they don't hide a server error for the same field. */
function stripEmpty(errors: FieldErrors): FieldErrors {
  return Object.fromEntries(Object.entries(errors).filter(([, value]) => value !== undefined));
}
