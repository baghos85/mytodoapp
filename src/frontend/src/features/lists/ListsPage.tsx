import { useId, useState } from 'react';
import { Link } from 'react-router';
import { NetworkError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';
import { Skeleton } from '../../shared/ui/Skeleton';
import { OFFLINE_UNAVAILABLE_MESSAGE } from '../tasks/TaskList';
import { useLists } from './hooks';
import { ListDialog } from './ListDialog';
import styles from './ListsPage.module.css';
import { LISTS_LOAD_ERROR_MESSAGE, OFFLINE_LISTS_MESSAGE, openTaskCountLabel } from './messages';
import type { TaskListDto } from './types';

/**
 * Lists (`/lists`, SPEC 6.3): every list in API order (Inbox first, SPEC 5.4) with its open-task count,
 * always a number incl. `0` (SPEC 6.2 Counts), each linking to `/lists/:listId`; "+ New list" opens the
 * create dialog. Mainly the entry point to lists on mobile.
 */
export function ListsPage() {
  const online = useOnlineStatus();
  const offlineId = useId();
  const [creating, setCreating] = useState(false);

  return (
    <div className={styles.page}>
      <div className={styles.header}>
        <h1>Lists</h1>
        <Button
          aria-haspopup="dialog"
          disabled={!online}
          aria-describedby={online ? undefined : offlineId}
          onClick={() => setCreating(true)}
        >
          <Icon name="plus" size={20} />
          New list
        </Button>
      </div>
      {!online && (
        <p id={offlineId} className="visually-hidden">
          {OFFLINE_LISTS_MESSAGE}
        </p>
      )}
      <ListsContent />
      <ListDialog open={creating} onClose={() => setCreating(false)} />
    </div>
  );
}

/** Loading, error and offline states (SPEC 6.5), then the lists. */
function ListsContent() {
  const online = useOnlineStatus();
  const query = useLists();

  if (query.data) {
    if (query.data.items.length === 0) return <p className={styles.empty}>No lists yet.</p>;
    return (
      <ul className={styles.list}>
        {query.data.items.map((list) => (
          <ListLink key={list.id} list={list} />
        ))}
      </ul>
    );
  }

  if (query.isError) {
    if (!online && query.error instanceof NetworkError) {
      return <p className={styles.message}>{OFFLINE_UNAVAILABLE_MESSAGE}</p>;
    }
    return (
      <div role="alert" className={styles.error}>
        <p>{LISTS_LOAD_ERROR_MESSAGE}</p>
        <Button variant="secondary" loading={query.isFetching} onClick={() => void query.refetch()}>
          Retry
        </Button>
      </div>
    );
  }

  return <Skeleton rows={3} label="Loading lists…" />;
}

/**
 * Accessible name "Inbox, 3 open tasks" (one hidden text, so no browser merges the parts differently);
 * the visible count is just the number.
 */
function ListLink({ list }: { list: TaskListDto }) {
  return (
    <li>
      <Link to={`/lists/${encodeURIComponent(list.id)}`} className={styles.link}>
        <Icon name="lists" size={20} />
        <span className={styles.name} aria-hidden="true">
          {list.name}
        </span>
        <span className={styles.count} aria-hidden="true">
          {list.openTaskCount}
        </span>
        <span className="visually-hidden">{`${list.name}, ${openTaskCountLabel(list.openTaskCount)}`}</span>
      </Link>
    </li>
  );
}
