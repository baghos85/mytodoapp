import { useEffect, useId, useRef, useState, type FormEvent } from 'react';
import { Link, useLocation, useNavigate } from 'react-router';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import formStyles from '../../shared/ui/Form.module.css';
import { TextField } from '../../shared/ui/TextField';
import styles from './AuthPage.module.css';
import { useLogin, type LoginPageState } from './hooks';
import { loginErrorMessage, OFFLINE_SIGN_IN_MESSAGE, validateEmail } from './messages';

interface FieldErrors {
  email?: string;
  password?: string;
}

function isLoginPageState(value: unknown): value is LoginPageState {
  return typeof value === 'object' && value !== null;
}

/**
 * Sign in (SPEC 6.3). On success the route guard (`RedirectIfSignedIn`) goes to `returnUrl` or `/today`.
 */
export function LoginPage() {
  const location = useLocation();
  const navigate = useNavigate();
  const online = useOnlineStatus();
  const loginMutation = useLogin();
  const offlineNoteId = useId();
  const statusId = useId();
  const emailRef = useRef<HTMLInputElement>(null);
  const passwordRef = useRef<HTMLInputElement>(null);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [errors, setErrors] = useState<FieldErrors>({});

  // Read once, then removed from the history entry, so a reload doesn't show it again.
  const [accountDeleted] = useState(
    () => isLoginPageState(location.state) && location.state.accountDeleted === true,
  );
  const hasState = location.state !== null && location.state !== undefined;
  const currentUrl = `${location.pathname}${location.search}${location.hash}`;
  useEffect(() => {
    if (hasState) void navigate(currentUrl, { replace: true, state: null });
  }, [hasState, currentUrl, navigate]);

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const trimmedEmail = email.trim();
    const next: FieldErrors = {
      email: validateEmail(trimmedEmail),
      password: password ? undefined : 'Enter your password.',
    };
    setErrors(next);
    if (next.email) emailRef.current?.focus();
    else if (next.password) passwordRef.current?.focus();
    else loginMutation.mutate({ email: trimmedEmail, password });
  };

  return (
    <div className={styles.page}>
      <p className={styles.brand}>MyTodoApp</p>
      {/* Focus moves to the heading after navigation, so the status is read with it. */}
      <h1 aria-describedby={accountDeleted ? statusId : undefined}>Sign in</h1>
      {accountDeleted && (
        <p id={statusId} role="status" className={formStyles.status}>
          Your account has been deleted.
        </p>
      )}
      {!online && (
        <p id={offlineNoteId} className={formStyles.note}>
          {OFFLINE_SIGN_IN_MESSAGE}
        </p>
      )}
      <form className={formStyles.form} noValidate onSubmit={handleSubmit}>
        {loginMutation.isError && (
          <p role="alert" className={formStyles.formError}>
            {loginErrorMessage(loginMutation.error)}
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
          autoComplete="current-password"
          value={password}
          onChange={(e) => setPassword(e.target.value)}
          error={errors.password}
        />
        <Button
          type="submit"
          className={formStyles.fullWidth}
          loading={loginMutation.isPending}
          disabled={!online}
          aria-describedby={online ? undefined : offlineNoteId}
        >
          Sign in
        </Button>
      </form>
      <p>
        Don&apos;t have an account?{' '}
        <Link to="/register" className={styles.link}>
          Create an account
        </Link>
      </p>
      <footer className={styles.footer}>
        <Link to="/privacy" className={styles.link}>
          Privacy
        </Link>
      </footer>
    </div>
  );
}
