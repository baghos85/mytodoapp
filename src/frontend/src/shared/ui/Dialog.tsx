import { useEffect, useId, useRef, type ReactNode, type SyntheticEvent } from 'react';
import styles from './Dialog.module.css';

export interface DialogProps {
  open: boolean;
  /** Called when the dialog closes (Esc, the close button, or `open` set to false by the parent). */
  onClose: () => void;
  title: string;
  children: ReactNode;
  /** `modal` = centred on desktop, full-screen sheet on mobile (SPEC 6.2); `drawer` = slides in from the left. */
  variant?: 'modal' | 'drawer';
  /**
   * `false` while a request runs that must finish in this dialog (e.g. a delete that then navigates):
   * Esc and the close button do nothing. Defaults to `true`.
   */
  dismissible?: boolean;
}

/**
 * Native `<dialog>` opened with `showModal()`: the browser traps focus, makes the page inert and closes on
 * Esc (SPEC 7.3). Focus returns to the element that opened it, unless something else (e.g. a route
 * change) has already moved focus out of the dialog. Give every control that opens a dialog
 * `aria-haspopup="dialog"`: Safari needs it (below).
 */
export function Dialog({
  open,
  onClose,
  title,
  children,
  variant = 'modal',
  dismissible = true,
}: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const opener = useRef<HTMLElement | null>(null);
  const titleId = useId();

  // Safari doesn't focus a clicked button, but an ancestor such as `<main>` or nothing (#88). Focus the
  // opener before its click handler runs, as other browsers do. Every mounted dialog listens; focusing an
  // already focused element does nothing.
  useEffect(() => {
    const focusOpener = ({ target }: MouseEvent) => {
      if (!(target instanceof Element)) return;
      target.closest<HTMLElement>('[aria-haspopup="dialog"]')?.focus({ preventScroll: true });
    };
    document.addEventListener('click', focusOpener, true);
    return () => document.removeEventListener('click', focusOpener, true);
  }, []);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    if (open && !dialog.open) {
      opener.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      dialog.showModal();
    } else if (!open && dialog.open) {
      dialog.close();
    }
  }, [open]);

  const handleClose = (event: SyntheticEvent<HTMLDialogElement>) => {
    // React propagates `close` through the component tree although the DOM event doesn't bubble: a
    // nested dialog (e.g. a delete confirmation) closing must not close this one.
    if (event.target !== event.currentTarget) return;
    // The `close` event is queued as a task, so it can arrive after a navigation that closed the dialog
    // has already moved focus to the new page's heading (#54). Only return focus to the opener if it is
    // still inside the dialog or nowhere (on `body`).
    const active = document.activeElement;
    if (!active || active === document.body || event.currentTarget.contains(active)) {
      // First take focus out of the closing dialog, so it isn't left there if the opener is gone.
      if (active instanceof HTMLElement) active.blur();
      opener.current?.focus();
    }
    opener.current = null;
    onClose();
  };

  // Esc fires `cancel` before `close`; cancelling it keeps the dialog open.
  const handleCancel = (event: SyntheticEvent<HTMLDialogElement>) => {
    if (!dismissible && event.target === event.currentTarget) event.preventDefault();
  };

  return (
    <dialog
      ref={ref}
      className={`${styles.dialog} ${styles[variant] ?? ''}`}
      aria-labelledby={titleId}
      onClose={handleClose}
      onCancel={handleCancel}
    >
      <div className={styles.header}>
        <h2 id={titleId} className={styles.title}>
          {title}
        </h2>
        <button
          type="button"
          className={styles.close}
          aria-label="Close"
          disabled={!dismissible}
          onClick={() => ref.current?.close()}
        >
          <svg viewBox="0 0 24 24" width="24" height="24" aria-hidden="true" focusable="false">
            <path
              d="M6 6l12 12M18 6L6 18"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
            />
          </svg>
        </button>
      </div>
      <div className={styles.body}>{children}</div>
    </dialog>
  );
}
