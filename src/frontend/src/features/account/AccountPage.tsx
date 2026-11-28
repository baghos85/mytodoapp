import { useId, useState } from 'react';
import { Link } from 'react-router';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { useMe } from '../auth/hooks';
import { SignOutButton } from '../auth/SignOutButton';
import styles from './AccountPage.module.css';
import { DeleteAccountDialog, OFFLINE_DELETE_MESSAGE } from './DeleteAccountDialog';

/** Account settings (SPEC 6.3): email, sign out, privacy link and the danger zone. */
export function AccountPage() {
  const { data: user } = useMe();
  const online = useOnlineStatus();
  const [deleteOpen, setDeleteOpen] = useState(false);
  const dangerHeadingId = useId();
  const offlineId = useId();

  return (
    <div className={styles.page}>
      <h1>Account</h1>

      <section className={styles.section} aria-label="Signed in">
        <p>
          <span className={styles.caption}>Signed in as</span>
          <strong className={styles.email}>{user?.email}</strong>
        </p>
        <p>
          <SignOutButton />
        </p>
        <p>
          <Link to="/privacy" className={styles.link}>
            Privacy notice
          </Link>
        </p>
      </section>

      <section className={`${styles.section} ${styles.danger}`} aria-labelledby={dangerHeadingId}>
        <h2 id={dangerHeadingId}>Danger zone</h2>
        <p>Permanently delete your account, all your lists and all your tasks.</p>
        <p>
          <Button
            variant="danger"
            aria-haspopup="dialog"
            disabled={!online}
            aria-describedby={online ? undefined : offlineId}
            onClick={() => setDeleteOpen(true)}
          >
            Delete my account
          </Button>
        </p>
        {!online && (
          <p id={offlineId} className={styles.caption}>
            {OFFLINE_DELETE_MESSAGE}
          </p>
        )}
      </section>

      <DeleteAccountDialog open={deleteOpen} onClose={() => setDeleteOpen(false)} />
    </div>
  );
}
