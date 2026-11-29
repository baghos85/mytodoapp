import styles from './CountLabel.module.css';

interface CountLabelProps {
  /** Visible name, e.g. "Inbox". */
  label: string;
  /** Visible count, e.g. `3` or "500+". Always shown, incl. `0` (SPEC 6.2 Counts). */
  count: number | string;
  /** Spoken count, e.g. "3 open tasks"; the accessible name becomes "Inbox, 3 open tasks". */
  countLabel: string;
}

/**
 * The name and count inside a navigation link (sidebar, `/lists`). The accessible name is one
 * visually-hidden text and the visible parts are `aria-hidden`: names built from several hidden spans
 * lose their spaces in some browsers (docs/LEARNINGS.md, 2026-11-29). Place it in a flex container.
 */
export function CountLabel({ label, count, countLabel }: CountLabelProps) {
  return (
    <>
      <span className={styles.label} aria-hidden="true">
        {label}
      </span>
      <span className={styles.count} aria-hidden="true">
        {count}
      </span>
      <span className="visually-hidden">{`${label}, ${countLabel}`}</span>
    </>
  );
}
