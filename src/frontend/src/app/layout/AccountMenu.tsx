import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react';
import { Link } from 'react-router';
import { useMe } from '../../features/auth/hooks';
import { SignOutButton } from '../../features/auth/SignOutButton';
import styles from './AccountMenu.module.css';
import { Icon } from './Icon';

/**
 * Account menu in the mobile top bar (SPEC 6.2): the signed-in email, "Account" and "Sign out".
 * A disclosure button + panel (not an ARIA `menu`): Tab moves through it, Esc closes it and returns focus
 * to the button, and it closes on a click outside.
 */
export function AccountMenu() {
  const { data: user } = useMe();
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    if (!open) return;
    const closeOnOutsideClick = (event: PointerEvent) => {
      if (event.target instanceof Node && !rootRef.current?.contains(event.target)) setOpen(false);
    };
    document.addEventListener('pointerdown', closeOnOutsideClick);
    return () => document.removeEventListener('pointerdown', closeOnOutsideClick);
  }, [open]);

  const handleKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && open) {
      setOpen(false);
      buttonRef.current?.focus();
    }
  };

  return (
    // Escape anywhere inside the menu closes it; the handler only listens, it adds no interaction.
    // eslint-disable-next-line jsx-a11y/no-static-element-interactions
    <div ref={rootRef} className={styles.root} onKeyDown={handleKeyDown}>
      <button
        ref={buttonRef}
        type="button"
        className={styles.button}
        aria-label="Account menu"
        aria-expanded={open}
        aria-controls={panelId}
        onClick={() => setOpen((value) => !value)}
      >
        <Icon name="account" />
      </button>
      <div id={panelId} className={styles.panel} hidden={!open}>
        <p className={styles.email}>
          <span className={styles.caption}>Signed in as</span> {user?.email}
        </p>
        <ul className={styles.items}>
          <li>
            <Link to="/account" className={styles.item} onClick={() => setOpen(false)}>
              Account
            </Link>
          </li>
          <li>
            <SignOutButton variant="ghost" className={styles.item} />
          </li>
        </ul>
      </div>
    </div>
  );
}

/** Account section at the bottom of the sidebar (desktop, tablet drawer; SPEC 6.2). */
export function SidebarAccount({ onNavigate }: { onNavigate?: () => void }) {
  const { data: user } = useMe();
  return (
    <section aria-label="Account" className={styles.sidebarSection}>
      <p className={styles.email}>
        <span className={styles.caption}>Signed in as</span> {user?.email}
      </p>
      <ul className={styles.items}>
        <li>
          <Link to="/account" className={styles.item} onClick={onNavigate}>
            Account
          </Link>
        </li>
        <li>
          <SignOutButton variant="ghost" className={styles.item} />
        </li>
      </ul>
    </section>
  );
}
