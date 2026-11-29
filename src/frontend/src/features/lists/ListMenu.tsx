import { useEffect, useId, useRef, useState, type FocusEvent, type KeyboardEvent } from 'react';
import styles from './ListMenu.module.css';

interface ListMenuProps {
  onRename: () => void;
  onDelete: () => void;
  /** Disabled, e.g. offline (SPEC 6.5). */
  disabled?: boolean;
  /** Id of the text that explains why it is disabled. */
  describedBy?: string;
}

/**
 * The list page's menu (SPEC 6.3): "Rename" and "Delete". A disclosure button + panel (not an ARIA
 * `menu`), like the account menu: Tab moves through it, Esc closes it and returns focus to the button,
 * and it closes on a click outside. Choosing an item puts focus back on the button first, so the dialog
 * it opens returns focus there.
 */
export function ListMenu({ onRename, onDelete, disabled = false, describedBy }: ListMenuProps) {
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  const expanded = open && !disabled;

  useEffect(() => {
    if (!expanded) return;
    const closeOnOutsideClick = (event: PointerEvent) => {
      if (event.target instanceof Node && !rootRef.current?.contains(event.target)) setOpen(false);
    };
    document.addEventListener('pointerdown', closeOnOutsideClick);
    return () => document.removeEventListener('pointerdown', closeOnOutsideClick);
  }, [expanded]);

  const handleKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'Escape' && expanded) {
      setOpen(false);
      buttonRef.current?.focus();
    }
  };

  // Focus moved outside the open menu (Tab): close it, so it doesn't cover that element.
  const handleBlur = (event: FocusEvent) => {
    const next = event.relatedTarget;
    if (expanded && next instanceof Node && !rootRef.current?.contains(next)) setOpen(false);
  };

  const choose = (action: () => void) => {
    buttonRef.current?.focus();
    setOpen(false);
    action();
  };

  return (
    // Escape / focus leaving the menu close it; the handlers only listen, they add no interaction.
    // eslint-disable-next-line jsx-a11y/no-static-element-interactions
    <div ref={rootRef} className={styles.root} onKeyDown={handleKeyDown} onBlur={handleBlur}>
      <button
        ref={buttonRef}
        type="button"
        className={styles.button}
        aria-label="List actions"
        aria-expanded={expanded}
        aria-controls={panelId}
        disabled={disabled}
        aria-describedby={describedBy}
        onClick={() => setOpen((value) => !value)}
      >
        <span className={styles.dots} aria-hidden="true" />
      </button>
      <ul id={panelId} className={styles.panel} hidden={!expanded}>
        <li>
          <button type="button" className={styles.item} onClick={() => choose(onRename)}>
            Rename
          </button>
        </li>
        <li>
          <button
            type="button"
            className={`${styles.item} ${styles.danger}`}
            onClick={() => choose(onDelete)}
          >
            Delete
          </button>
        </li>
      </ul>
    </div>
  );
}
