import { useId, useState } from 'react';
import { Link, useParams } from 'react-router';
import { NetworkError } from '../../shared/api/errors';
import { useOnlineStatus } from '../../shared/hooks/useOnlineStatus';
import { usePageTitle } from '../../shared/hooks/usePageTitle';
import { useTimeZone } from '../../shared/hooks/useTimeZone';
import { useToday } from '../../shared/hooks/useToday';
import { Button } from '../../shared/ui/Button';
import { Icon } from '../../shared/ui/Icon';
import { Skeleton } from '../../shared/ui/Skeleton';
import { useListTasks } from '../tasks/hooks';
import { OFFLINE_TASKS_MESSAGE } from '../tasks/messages';
import { QuickAdd } from '../tasks/QuickAdd';
import { TaskDialog } from '../tasks/TaskDialog';
import {
  LOAD_ERROR_MESSAGE,
  OFFLINE_UNAVAILABLE_MESSAGE,
  TaskList,
  TaskQueryState,
} from '../tasks/TaskList';
import type { TaskRowProps } from '../tasks/TaskRow';
import { useTaskViewControls } from '../views/useTaskViewControls';
import { DeleteListDialog } from './DeleteListDialog';
import { useList } from './hooks';
import { ListDialog } from './ListDialog';
import { ListMenu } from './ListMenu';
import styles from './ListPage.module.css';
import { isListGone, OFFLINE_LISTS_MESSAGE } from './messages';
import type { TaskListDto } from './types';

export const LIST_EMPTY_MESSAGE = 'No tasks in this list. Add one above.';
export const LIST_NOT_FOUND_MESSAGE = "This list doesn't exist.";
/** Shown in "Completed (n)" when `status=completed` was `truncated` (SPEC 6.3, max 500 per response). */
const TRUNCATED_COUNT = '500+';

/**
 * One list (`/lists/:listId`, SPEC 6.3). Keyed by the id, so moving to another list starts fresh (the
 * "Completed" section collapsed and not loaded).
 */
export function ListPage() {
  const { listId = '' } = useParams();
  return <ListView key={listId} listId={listId} />;
}

type RowProps = Omit<TaskRowProps, 'task'>;

/**
 * The list's name as the heading and page title; a menu with Rename / Delete (not for the Inbox); quick
 * add (no due date, Medium); open tasks in server order (SPEC 5.4) with priority, due date and Overdue;
 * a collapsed "Completed" section. `404` from the list or its tasks (missing, not owned, malformed id)
 * shows only "This list doesn't exist." (SPEC 4.1: never leak existence).
 */
function ListView({ listId }: { listId: string }) {
  const list = useList(listId);
  const openTasks = useListTasks(listId, 'open');
  const timeZone = useTimeZone();
  const today = useToday(timeZone);
  const { online, offlineId, dialog, rowProps } = useTaskViewControls();
  const listsOfflineId = useId();
  const [renaming, setRenaming] = useState(false);
  const [deleting, setDeleting] = useState(false);

  const gone = isListGone(list.error) || isListGone(openTasks.error);
  usePageTitle(gone ? 'List not found' : list.data?.name);

  if (gone) {
    return (
      <div className={styles.page}>
        <h1>{LIST_NOT_FOUND_MESSAGE}</h1>
        <p>
          <Link to="/today">Go to Today</Link>
        </p>
      </div>
    );
  }

  const current = list.data;
  const listRowProps: RowProps = { ...rowProps, today, showDueDate: true, showListName: false };

  return (
    <div className={styles.page}>
      <div className={styles.header}>
        <h1 className={styles.heading}>{current?.name ?? 'List'}</h1>
        {current && (
          <div className={styles.actions}>
            <Button
              variant="secondary"
              aria-haspopup="dialog"
              disabled={!online}
              aria-describedby={rowProps.describedBy}
              onClick={dialog.openCreate}
            >
              <Icon name="plus" size={20} />
              Add task
            </Button>
            {!current.isDefault && (
              <ListMenu
                onRename={() => setRenaming(true)}
                onDelete={() => setDeleting(true)}
                disabled={!online}
                describedBy={online ? undefined : listsOfflineId}
              />
            )}
          </div>
        )}
      </div>
      {!online && (
        <>
          <p id={offlineId} className="visually-hidden">
            {OFFLINE_TASKS_MESSAGE}
          </p>
          <p id={listsOfflineId} className="visually-hidden">
            {OFFLINE_LISTS_MESSAGE}
          </p>
        </>
      )}
      {current ? (
        <>
          <QuickAdd
            dueDate={null}
            label={`Add a task to ${current.name}`}
            list={current}
            disabled={!online}
            describedBy={rowProps.describedBy}
          />
          <TaskQueryState query={openTasks}>
            {(data) =>
              data.items.length === 0 ? (
                <p className={styles.empty}>{LIST_EMPTY_MESSAGE}</p>
              ) : (
                <div className={styles.section}>
                  <TaskList tasks={data.items} {...listRowProps} />
                  {data.truncated && <p className={styles.notice}>Showing the first 500 tasks.</p>}
                </div>
              )
            }
          </TaskQueryState>
          <CompletedSection listId={listId} rowProps={listRowProps} />
          <TaskDialog
            open={dialog.open}
            task={dialog.task}
            defaultListId={listId}
            onClose={dialog.close}
          />
          <ListDialogs
            list={current}
            renaming={renaming}
            deleting={deleting}
            onCloseRename={() => setRenaming(false)}
            onCloseDelete={() => setDeleting(false)}
          />
        </>
      ) : (
        <ListLoadState
          list={list}
          onRetry={() => {
            void list.refetch();
            if (openTasks.isError) void openTasks.refetch();
          }}
        />
      )}
    </div>
  );
}

interface ListLoadStateProps {
  list: ReturnType<typeof useList>;
  onRetry: () => void;
}

/** The list itself is not there yet: skeleton, error with Retry, or not available offline (SPEC 6.5). */
function ListLoadState({ list, onRetry }: ListLoadStateProps) {
  const online = useOnlineStatus();
  if (!list.isError) return <Skeleton rows={3} label="Loading tasks…" />;
  if (!online && list.error instanceof NetworkError) {
    return <p className={styles.message}>{OFFLINE_UNAVAILABLE_MESSAGE}</p>;
  }
  return (
    <div role="alert" className={styles.error}>
      <p>{LOAD_ERROR_MESSAGE}</p>
      <Button variant="secondary" loading={list.isFetching} onClick={onRetry}>
        Retry
      </Button>
    </div>
  );
}

interface CompletedSectionProps {
  listId: string;
  rowProps: RowProps;
}

/**
 * "Completed", collapsed by default (SPEC 6.3). `status=completed` is requested only on the first expand;
 * from then on the label shows the loaded count, or "500+" when the response was `truncated` (SPEC §9 Q1,
 * interim option (c): no count before that).
 */
function CompletedSection({ listId, rowProps }: CompletedSectionProps) {
  const [expanded, setExpanded] = useState(false);
  const [requested, setRequested] = useState(false);
  const query = useListTasks(listId, 'completed', requested);
  const headingId = useId();
  const panelId = useId();

  // Only data loaded since this page opened: older cached data could be out of date.
  const data = requested ? query.data : undefined;
  const count = data && (data.truncated ? TRUNCATED_COUNT : String(data.items.length));

  return (
    <section className={styles.section} aria-labelledby={headingId}>
      <h2 id={headingId} className={styles.sectionHeading}>
        <button
          type="button"
          className={styles.disclosure}
          aria-expanded={expanded}
          aria-controls={panelId}
          onClick={() => {
            setExpanded((value) => !value);
            setRequested(true);
          }}
        >
          <span className={styles.chevron} aria-hidden="true" />
          {count === undefined ? 'Completed' : `Completed (${count})`}
        </button>
      </h2>
      <div id={panelId} className={styles.section} hidden={!expanded}>
        {expanded && (
          <TaskQueryState query={query}>
            {(loaded) =>
              loaded.items.length === 0 ? (
                <p className={styles.notice}>No completed tasks in this list.</p>
              ) : (
                <>
                  <TaskList tasks={loaded.items} {...rowProps} />
                  {loaded.truncated && (
                    <p className={styles.notice}>Showing the 500 most recently completed tasks.</p>
                  )}
                </>
              )
            }
          </TaskQueryState>
        )}
      </div>
    </section>
  );
}

interface ListDialogsProps {
  list: TaskListDto;
  renaming: boolean;
  deleting: boolean;
  onCloseRename: () => void;
  onCloseDelete: () => void;
}

/** Rename and delete (from #38); the Inbox has neither (SPEC 2.2 L1). */
function ListDialogs({ list, renaming, deleting, onCloseRename, onCloseDelete }: ListDialogsProps) {
  if (list.isDefault) return null;
  return (
    <>
      <ListDialog open={renaming} list={list} onClose={onCloseRename} />
      {/* Navigates to /lists itself after deleting, then drops this list's queries. */}
      <DeleteListDialog open={deleting} list={list} onClose={onCloseDelete} />
    </>
  );
}
