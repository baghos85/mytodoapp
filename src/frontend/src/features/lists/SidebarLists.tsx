import { useId, useState } from 'react';
import { NavLink } from 'react-router';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { CountLabel } from '../../shared/ui/CountLabel';
import { Icon } from '../../shared/ui/Icon';
import { Skeleton } from '../../shared/ui/Skeleton';
import { useLists } from './hooks';
import { ListDialog } from './ListDialog';
import { LISTS_LOAD_ERROR_MESSAGE, OFFLINE_LISTS_MESSAGE, openTaskCountLabel } from './messages';
import styles from './SidebarLists.module.css';

interface SidebarListsProps {
  /** Called after a list link is followed (the tablet drawer closes itself). */
  onNavigate?: () => void;
}

/**
 * The sidebar's "Lists" section (desktop, tablet drawer; SPEC 6.2): every list in API order (Inbox first,
 * SPEC 5.4) with its open-task count, always a number incl. `0`, each a link to `/lists/:listId`; then
 * "+ New list", which opens the create dialog (disabled offline). The list scrolls when it is long, so
 * the account section and the Privacy link below stay in reach.
 */
export function SidebarLists({ onNavigate }: SidebarListsProps) {
  const online = useOnlineStatus();
  const headingId = useId();
  const offlineId = useId();
  const [creating, setCreating] = useState(false);

  return (
    <nav aria-labelledby={headingId} className={styles.section}>
      <h2 id={headingId} className={styles.heading}>
        Lists
      </h2>
      <SidebarListsContent onNavigate={onNavigate} />
      <Button
        variant="ghost"
        className={styles.newList}
        aria-haspopup="dialog"
        disabled={!online}
        aria-describedby={online ? undefined : offlineId}
        onClick={() => setCreating(true)}
      >
        <Icon name="plus" size={20} />
        New list
      </Button>
      {!online && (
        <p id={offlineId} className="visually-hidden">
          {OFFLINE_LISTS_MESSAGE}
        </p>
      )}
      <ListDialog open={creating} onClose={() => setCreating(false)} />
    </nav>
  );
}

/**
 * Loading and error states stay inside the section (SPEC 6.5), so the rest of the sidebar keeps
 * working. The error is not an alert: the page shows its own, and this one would repeat on every page.
 */
function SidebarListsContent({ onNavigate }: SidebarListsProps) {
  const query = useLists();

  if (query.data) {
    return (
      <ul className={styles.list}>
        {query.data.items.map((list) => (
          <li key={list.id}>
            <NavLink
              to={`/lists/${encodeURIComponent(list.id)}`}
              onClick={onNavigate}
              className={({ isActive }) => `${styles.link} ${isActive ? styles.active : ''}`}
            >
              <CountLabel
                label={list.name}
                count={list.openTaskCount}
                countLabel={openTaskCountLabel(list.openTaskCount)}
              />
            </NavLink>
          </li>
        ))}
      </ul>
    );
  }

  if (query.isError) {
    return (
      <div className={styles.error}>
        <p>{LISTS_LOAD_ERROR_MESSAGE}</p>
        <Button variant="secondary" loading={query.isFetching} onClick={() => void query.refetch()}>
          Retry
        </Button>
      </div>
    );
  }

  return <Skeleton rows={2} label="Loading lists…" />;
}
