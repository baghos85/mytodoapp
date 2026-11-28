import { useId } from 'react';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button, type ButtonProps } from '../../shared/ui/Button';
import { useToast } from '../../shared/ui/useToast';
import { useLogout } from './hooks';

export const OFFLINE_SIGN_OUT_MESSAGE = 'You need a connection to sign out.';

type SignOutButtonProps = Pick<ButtonProps, 'variant' | 'className'>;

/**
 * "Sign out" (SPEC 6.2, 6.3): `POST /auth/logout`, then `clearClientData()` and `/login`. Disabled offline,
 * because the server must end the session; otherwise the cookie would keep the user signed in.
 */
export function SignOutButton({ variant = 'secondary', className }: SignOutButtonProps) {
  const online = useOnlineStatus();
  const logout = useLogout();
  const { showToast } = useToast();
  const offlineId = useId();

  return (
    <>
      <Button
        variant={variant}
        className={className}
        loading={logout.isPending}
        disabled={!online}
        aria-describedby={online ? undefined : offlineId}
        onClick={() =>
          logout.mutate(undefined, {
            onError: () =>
              showToast({ message: "Couldn't sign out. Please try again.", tone: 'error' }),
          })
        }
      >
        Sign out
      </Button>
      {!online && (
        <span id={offlineId} className="visually-hidden">
          {OFFLINE_SIGN_OUT_MESSAGE}
        </span>
      )}
    </>
  );
}
